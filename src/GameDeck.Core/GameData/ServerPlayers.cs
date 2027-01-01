using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.GameData;

/// <summary>
/// The players a server's whitelist turned away, as its log says, and letting them in:
/// for a game whose manifest names a whitelist GameDeck knows. The game adds them itself,
/// told over RCON, so it has to run. It needs the Players permission on the server.
/// </summary>
public sealed class ServerPlayers(
    UserManager<User> users,
    IServerStore servers,
    ContainerMonitor containers,
    ServerAccess access,
    GameCatalog catalog,
    IGameFiles files,
    IContainerRuntime runtime,
    GameRcon rcon,
    IActivityLog activity,
    TimeProvider time)
{
    /// <summary>How many of the log's latest lines are read: days of a small server's log.</summary>
    public const int LogLines = 10_000;

    /// <summary>The most bytes of whitelist.json the panel reads: thousands of players.</summary>
    public const int MaxWhitelistLength = 1024 * 1024;

    /// <summary>
    /// The players turned away in the latest <see cref="LogLines"/> lines of the log, and not
    /// let in since, the one who tried last first.
    /// </summary>
    public async Task<Result<TurnedAwayPlayers>> LoadAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default)
    {
        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (_, server, _, dataFolder) = found.Value;
        var log = await runtime.ReadLogsAsync(server.ContainerName, LogLines, cancellationToken);
        if (!log.Succeeded)
        {
            return log.Error;
        }

        var whitelisted = await WhitelistedAsync(dataFolder, cancellationToken);
        if (!whitelisted.Succeeded)
        {
            return whitelisted.Error;
        }

        var players = log.Value
            .Select(line => (line.At, Name: MinecraftWhitelist.TurnedAway(line.Text)))
            .Where(tried => tried.Name is { } name && !whitelisted.Value.Contains(name))
            .GroupBy(tried => tried.Name!, StringComparer.OrdinalIgnoreCase)
            .Select(tries => new TurnedAwayPlayer(tries.Last().Name!, tries.Last().At, tries.Count()))
            .OrderByDescending(player => player.LastTried)
            .ToList();
        return new TurnedAwayPlayers(ServerSummary.Of(server), IsRunning(server), players);
    }

    /// <summary>Has the game add the player to its whitelist, and records it in the activity log.</summary>
    public async Task<Result> LetInAsync(Actor actor, ServerId id, string player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);

        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (user, server, settings, dataFolder) = found.Value;
        if (!MinecraftWhitelist.IsName(player))
        {
            return ServerPlayerErrors.InvalidName(player);
        }

        if (!IsRunning(server))
        {
            return ServerPlayerErrors.NotRunning(server.Name);
        }

        var address = await rcon.AddressAsync(server.ContainerName, $"{dataFolder}/{settings.Settings}", settings, cancellationToken);
        if (!address.Succeeded)
        {
            return address.Error;
        }

        var replies = await rcon.SendAsync(address.Value, [$"whitelist add {player}"], cancellationToken);
        if (!replies.Succeeded)
        {
            return replies.Error;
        }

        // As the game answers, in English whatever the server's language.
        var reply = replies.Value[0];
        if (reply.StartsWith("Added ", StringComparison.Ordinal))
        {
            await activity.RecordAsync(
                new ActivityEntry(time.GetUtcNow(), ActivityAction.PlayerLetIn, user.UserId, user.UserName, server.Name, player),
                cancellationToken);
            return Result.Success();
        }

        return reply.Contains("already whitelisted", StringComparison.Ordinal)
            ? Result.Success()
            : ServerPlayerErrors.Refused(server.Name, player, reply);
    }

    // The user, the server, how to reach its game over RCON, and its data folder.
    private async Task<Result<(User User, Server Server, RconManifest Rcon, string DataFolder)>> FindAsync(
        Actor actor,
        ServerId id,
        CancellationToken cancellationToken)
    {
        if (await users.FindActiveAsync(actor) is not { } user)
        {
            return ServerErrors.NotSignedIn;
        }

        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        if (containers.IsPartOfGameDeck(server.ContainerName))
        {
            return ServerErrors.PartOfGameDeck(server.ContainerName);
        }

        if (!await access.MayAsync(user, id, ServerPermissions.Players, cancellationToken))
        {
            return ServerPlayerErrors.NotAllowed(server.Name);
        }

        if (server.Game is not { } gameId)
        {
            return ServerPlayerErrors.NoWhitelist(server.Name);
        }

        if (await catalog.FindAsync(gameId, cancellationToken) is not { } game)
        {
            return GameDataErrors.UnknownGame(gameId);
        }

        if (game.Whitelist is null || game.RconSettings() is not { } settings)
        {
            return ServerPlayerErrors.NoWhitelist(server.Name);
        }

        if (server.DataFolder is not { } dataFolder)
        {
            return ServerPlayerErrors.NoDataFolder(server.Name);
        }

        return files.IsAvailable ? (user, server, settings, dataFolder) : GameDataErrors.NoGameData;
    }

    // The players whitelist.json lets in; none while there is no such file, as before the game first starts.
    private async Task<Result<HashSet<string>>> WhitelistedAsync(string dataFolder, CancellationToken cancellationToken)
    {
        var file = $"{dataFolder}/{MinecraftWhitelist.File}";
        var opened = await files.OpenFileAsync(file, cancellationToken);
        if (!opened.Succeeded)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        await using var stream = opened.Value;
        var buffer = new byte[MaxWhitelistLength + 1];
        var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
        return read > MaxWhitelistLength
            ? ServerPlayerErrors.WhitelistTooLong(file)
            : MinecraftWhitelist.Names(buffer.AsSpan(0, read)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private bool IsRunning(Server server) => containers.StateOf(ServerSummary.Of(server)) == ServerState.Running;
}

/// <summary>The players a server's whitelist turned away.</summary>
/// <param name="Server">The server.</param>
/// <param name="IsRunning">Whether it runs, so its game can let them in.</param>
/// <param name="Players">The players, the one who tried last first.</param>
public sealed record TurnedAwayPlayers(ServerSummary Server, bool IsRunning, IReadOnlyList<TurnedAwayPlayer> Players);

/// <summary>A player the whitelist turned away.</summary>
/// <param name="Name">The name, as the player spelled it last.</param>
/// <param name="LastTried">When the player last tried to join.</param>
/// <param name="Tries">How often the log says the player tried.</param>
public sealed record TurnedAwayPlayer(string Name, DateTimeOffset LastTried, int Tries);

/// <summary>Why the panel could not list or let in the players a server's whitelist turned away.</summary>
public static class ServerPlayerErrors
{
    public static Error NotAllowed(string server) => new(
        "server-players.not-allowed",
        $"You may not let players into {server}. The owner can allow it with the Players permission.");

    public static Error NoWhitelist(string server) => new(
        "server-players.no-whitelist",
        $"{server} runs no game whose whitelist the panel knows. The owner can set its game.");

    public static Error NoDataFolder(string server) => new(
        "server-players.no-data-folder",
        $"{server} has no data folder set, so the panel cannot read its whitelist. The owner can set it.");

    public static Error WhitelistTooLong(string file) => new(
        "server-players.whitelist-too-long",
        $"{file} is longer than {ServerPlayers.MaxWhitelistLength / 1024 / 1024} MiB, more than a whitelist should be.");

    public static Error InvalidName(string player) => new(
        "server-players.invalid-name",
        $"{player} is not a player's name: that is 1 to 16 letters, digits and _.");

    public static Error NotRunning(string server) => new(
        "server-players.not-running",
        $"{server} is not running. Start it, then let the player in: the game adds them to its whitelist itself.");

    public static Error Refused(string server, string player, string reply) => new(
        "server-players.refused",
        $"{server} did not let {player} in. It said: {reply}");
}

using GameDeck.Core.Accounts;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.GameData;

/// <summary>
/// Finds a server's world for one who may change it, with the Files permission: what
/// restoring and uploading a world both check first. Backing it up checks the same with
/// the Stop/Restart permission instead.
/// </summary>
public sealed class WorldAccess(
    UserManager<User> users,
    IServerStore servers,
    ContainerMonitor containers,
    ServerAccess access,
    GameCatalog catalog,
    IGameFiles files)
{
    /// <summary>The user, the server and where its world is, in the game data folder.</summary>
    public Task<Result<ServerWorld>> FindAsync(Actor actor, ServerId id, CancellationToken cancellationToken) =>
        FindAsync(actor, id, ServerPermissions.Files, WorldRestoreErrors.NotAllowed, cancellationToken);

    /// <summary>
    /// The user, the server and where its world is, for one with the <paramref name="needed"/>
    /// permission; <paramref name="notAllowed"/> says, for the server's name, why one without it may not.
    /// </summary>
    public async Task<Result<ServerWorld>> FindAsync(
        Actor actor,
        ServerId id,
        ServerPermissions needed,
        Func<string, Error> notAllowed,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notAllowed);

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

        if (!await access.MayAsync(user, id, needed, cancellationToken))
        {
            return notAllowed(server.Name);
        }

        var located = await WorldOfAsync(server, cancellationToken);
        return located.Succeeded ? new ServerWorld(user, server, located.Value.World, located.Value.Marker, located.Value.Save) : located.Error;
    }

    /// <summary>The server and where its world is, for the panel acting on its own, such as its schedule.</summary>
    internal async Task<Result<(Server Server, string World, string Marker, WorldSave? Save)>> LocateAsync(ServerId id, CancellationToken cancellationToken)
    {
        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        if (containers.IsPartOfGameDeck(server.ContainerName))
        {
            return ServerErrors.PartOfGameDeck(server.ContainerName);
        }

        var located = await WorldOfAsync(server, cancellationToken);
        return located.Succeeded ? (server, located.Value.World, located.Value.Marker, located.Value.Save) : located.Error;
    }

    private async Task<Result<(string World, string Marker, WorldSave? Save)>> WorldOfAsync(Server server, CancellationToken cancellationToken)
    {
        if (server.Game is not { } gameId)
        {
            return WorldRestoreErrors.NoGame(server.Name);
        }

        if (await catalog.FindAsync(gameId, cancellationToken) is not { } game)
        {
            return GameDataErrors.UnknownGame(gameId);
        }

        if (server.DataFolder is not { } dataFolder)
        {
            return WorldRestoreErrors.NoDataFolder(server.Name);
        }

        if (!files.IsAvailable)
        {
            return GameDataErrors.NoGameData;
        }

        var save = game is { Backup: not null } && game.RconSettings() is { } rcon ? new WorldSave($"{dataFolder}/{rcon.Settings}", rcon) : null;
        return (GameFolder.World(dataFolder, game.World), game.World.Marker, save);
    }

    /// <summary>Whether the server runs, is stopped, or neither, so its world is left alone.</summary>
    public bool? IsRunning(Server server) => containers.StateOf(ServerSummary.Of(server)) switch
    {
        ServerState.Running => true,
        ServerState.Stopped => false,
        _ => null,
    };
}

/// <summary>A server's world, found for a user who may change it.</summary>
/// <param name="User">The user.</param>
/// <param name="Server">The server.</param>
/// <param name="World">The world's folder, in the game data folder.</param>
/// <param name="Marker">The file that shows a world is in a folder, such as level.dat.</param>
/// <param name="Save">How to have the game hold its world still while it runs; null if the panel must stop it.</param>
public sealed record ServerWorld(User User, Server Server, string World, string Marker, WorldSave? Save);

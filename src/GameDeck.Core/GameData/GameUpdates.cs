using GameDeck.Core.Accounts;
using GameDeck.Core.Backups;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.GameData;

/// <summary>
/// Updates a server's game by the steps its manifest gives, as an operation of
/// <see cref="ServerOperations"/>, so it never runs alongside a start or a stop of the same
/// server. After the first stop, the panel keeps an undo point of the world and backs it
/// up to every backup destination that is not paused; without one, by hand, the undo point
/// is all, and the schedule does not update. A server that was off stays off: the steps that
/// start it, and wait for its log, are left out. It needs the Stop/Restart permission, as
/// it stops and starts the server.
/// </summary>
public sealed class GameUpdates(
    UserManager<User> users,
    IServerStore servers,
    ContainerMonitor containers,
    ServerAccess access,
    GameCatalog catalog,
    IGameFiles files,
    BackupTargets targets,
    BackupRetentionPolicy retention,
    ServerOperations operations,
    GameUpdateRun run)
{
    /// <summary>How long a step waits for its line in the log.</summary>
    public static TimeSpan LogWait { get; } = TimeSpan.FromMinutes(15);

    /// <summary>Begins the update and returns; <see cref="ServerOperations"/> tells how it goes.</summary>
    public async Task<Result> UpdateAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default)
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

        if (!await access.MayAsync(user, id, ServerPermissions.StopRestart, cancellationToken))
        {
            return GameUpdateErrors.NotAllowed(server.Name);
        }

        return await BeginAsync(server, Requester.Of(user), onSchedule: false, cancellationToken);
    }

    /// <summary>
    /// Begins the update the server's schedule asks for, as <see cref="UpdateAsync"/> does for
    /// a user, but only with a backup destination to back the world up to first.
    /// </summary>
    internal async Task<Result> UpdateOnScheduleAsync(ServerId id, Requester schedule, CancellationToken cancellationToken)
    {
        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        if (containers.IsPartOfGameDeck(server.ContainerName))
        {
            return ServerErrors.PartOfGameDeck(server.ContainerName);
        }

        return await BeginAsync(server, schedule, onSchedule: true, cancellationToken);
    }

    /// <summary>Whether the panel knows how to update the server's game, so a schedule may.</summary>
    internal async Task<Result> CanUpdateAsync(Server server, CancellationToken cancellationToken) =>
        await FindUpdateAsync(server, cancellationToken) is { Succeeded: false } cannot ? cannot.Error : Result.Success();

    private async Task<Result> BeginAsync(Server server, Requester requestedBy, bool onSchedule, CancellationToken cancellationToken)
    {
        var found = await FindUpdateAsync(server, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (game, steps, dataFolder) = found.Value;
        if (!files.IsAvailable)
        {
            return GameDataErrors.NoGameData;
        }

        var wasRunning = containers.StateOf(ServerSummary.Of(server)) switch
        {
            ServerState.Running => true,
            ServerState.Stopped => false,
            _ => (bool?)null,
        };
        if (wasRunning is not { } running)
        {
            return GameUpdateErrors.NotNow(server.Name);
        }

        var destinations = await targets.LoadAsync(withPaused: false, cancellationToken);
        if (!destinations.Succeeded)
        {
            return destinations.Error;
        }

        if (destinations.Value.Count == 0 && onSchedule)
        {
            return GameUpdateErrors.NoBackupDestination(server.Name);
        }

        var backup = destinations.Value.Count == 0 ? null : new GameUpdateBackup(destinations.Value, await retention.CurrentAsync(cancellationToken));
        var plan = new GameUpdatePlan(server.Id, server.ContainerName, dataFolder, GameFolder.World(dataFolder, game.World), steps, running, backup);
        return operations.BeginWork(server, ServerOperation.Update, requestedBy, () => run.RunAsync(plan)) is { Succeeded: false } refused
            ? refused.Error
            : Result.Success();
    }

    // The game from the catalog, how to update it, and where its data is.
    private async Task<Result<(GameManifest Game, IReadOnlyList<GameStep> Steps, string DataFolder)>> FindUpdateAsync(Server server, CancellationToken cancellationToken)
    {
        if (server.Game is not { } gameId)
        {
            return GameUpdateErrors.NoGame(server.Name);
        }

        if (await catalog.FindAsync(gameId, cancellationToken) is not { } game)
        {
            return GameDataErrors.UnknownGame(gameId);
        }

        if (game.Update is not { Count: > 0 } steps)
        {
            return GameUpdateErrors.NoSteps(game.Name);
        }

        return server.DataFolder is { } dataFolder ? (game, steps, dataFolder) : GameUpdateErrors.NoDataFolder(server.Name);
    }
}

/// <summary>What an update does to a server.</summary>
/// <param name="Server">The server.</param>
/// <param name="Container">The server's container.</param>
/// <param name="DataFolder">The server's data folder, in the game data folder.</param>
/// <param name="World">The world's folder, in the game data folder.</param>
/// <param name="Steps">The steps, as the manifest gives them.</param>
/// <param name="WasRunning">Whether the server ran when the update began.</param>
/// <param name="Backup">Where the world is backed up to after the first stop; null if there is no destination.</param>
public sealed record GameUpdatePlan(
    ServerId Server,
    string Container,
    string DataFolder,
    string World,
    IReadOnlyList<GameStep> Steps,
    bool WasRunning,
    GameUpdateBackup? Backup);

/// <summary>Where an update backs the world up to, and which of the server's backups the destinations keep after.</summary>
/// <param name="Destinations">The destinations, in turn.</param>
/// <param name="Keep">The retention policy.</param>
public sealed record GameUpdateBackup(IReadOnlyList<BackupTarget> Destinations, BackupRetention Keep);

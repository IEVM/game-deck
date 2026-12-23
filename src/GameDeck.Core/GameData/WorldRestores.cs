using GameDeck.Core.Accounts;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.GameData;

/// <summary>
/// Shows a server's world and its undo points, and puts an undo point back as its world,
/// as an operation of <see cref="ServerOperations"/>, so it never runs alongside a start, a
/// stop or an update of the same server. A server that runs is stopped for it and started
/// again; one that was off stays off. The world it replaces becomes an undo point in turn.
/// Both need the Files permission.
/// </summary>
public sealed class WorldRestores(
    UserManager<User> users,
    IServerStore servers,
    ContainerMonitor containers,
    ServerAccess access,
    GameCatalog catalog,
    IGameFiles files,
    UndoPoints undoPoints,
    ServerOperations operations,
    WorldRestoreRun run)
{
    /// <summary>The server's world, with its size if it is there, and its undo points, newest first.</summary>
    public async Task<Result<WorldUndoPoints>> ListAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default)
    {
        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var world = found.Value.World;
        long? size = await files.FolderExistsAsync(world, cancellationToken) ? await files.MeasureAsync(world, cancellationToken) : null;
        return new WorldUndoPoints(world, size, await undoPoints.ListAsync(world, cancellationToken));
    }

    /// <summary>Begins putting the undo point back and returns; <see cref="ServerOperations"/> tells how it goes.</summary>
    /// <param name="actor">Who asks.</param>
    /// <param name="id">The server.</param>
    /// <param name="point">The undo point's folder, as <see cref="ListAsync"/> gives it.</param>
    /// <param name="cancellationToken">Ends the checks before it begins.</param>
    public async Task<Result> RestoreAsync(Actor actor, ServerId id, string point, CancellationToken cancellationToken = default)
    {
        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (user, server, world) = found.Value;
        if (!await undoPoints.HasAsync(world, point, cancellationToken))
        {
            return GameDataErrors.NotAnUndoPoint(point);
        }

        var wasRunning = containers.StateOf(ServerSummary.Of(server)) switch
        {
            ServerState.Running => true,
            ServerState.Stopped => false,
            _ => (bool?)null,
        };
        if (wasRunning is not { } running)
        {
            return WorldRestoreErrors.NotNow(server.Name);
        }

        var plan = new WorldRestorePlan(server.ContainerName, world, point, running);
        return operations.BeginWork(server, ServerOperation.Restore, user, () => run.RunAsync(plan)) is { Succeeded: false } refused
            ? refused.Error
            : Result.Success();
    }

    // The user, the server and where its world is, if the user may change it.
    private async Task<Result<(User User, Server Server, string World)>> FindAsync(Actor actor, ServerId id, CancellationToken cancellationToken)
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

        if (!await access.MayAsync(user, id, ServerPermissions.Files, cancellationToken))
        {
            return WorldRestoreErrors.NotAllowed(server.Name);
        }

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

        return (user, server, GameFolder.World(dataFolder, game.World));
    }
}

/// <summary>A server's world and its undo points.</summary>
/// <param name="World">The world's folder, in the game data folder.</param>
/// <param name="Size">How many bytes its files hold; null if there is no world yet.</param>
/// <param name="Points">Its undo points, newest first.</param>
public sealed record WorldUndoPoints(string World, long? Size, IReadOnlyList<UndoPoint> Points);

/// <summary>What putting an undo point back does to a server.</summary>
/// <param name="Container">The server's container.</param>
/// <param name="World">The world's folder, in the game data folder.</param>
/// <param name="Point">The undo point to put back.</param>
/// <param name="WasRunning">Whether the server ran when it began.</param>
public sealed record WorldRestorePlan(string Container, string World, string Point, bool WasRunning);

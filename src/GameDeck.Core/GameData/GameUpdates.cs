using GameDeck.Core.Accounts;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.GameData;

/// <summary>
/// Updates a server's game by the steps its manifest gives, as an operation of
/// <see cref="ServerOperations"/>, so it never runs alongside a start or a stop of the same
/// server. After the first stop, the panel keeps an undo point of the world. A server that
/// was off stays off: the steps that start it, and wait for its log, are left out. It needs
/// the Stop/Restart permission, as it stops and starts the server.
/// </summary>
public sealed class GameUpdates(
    UserManager<User> users,
    IServerStore servers,
    ContainerMonitor containers,
    ServerAccess access,
    GameCatalog catalog,
    IGameFiles files,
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

        if (server.DataFolder is not { } dataFolder)
        {
            return GameUpdateErrors.NoDataFolder(server.Name);
        }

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

        var plan = new GameUpdatePlan(server.ContainerName, dataFolder, GameFolder.World(dataFolder, game.World), steps, running);
        return operations.BeginWork(server, ServerOperation.Update, Requester.Of(user), () => run.RunAsync(plan)) is { Succeeded: false } refused
            ? refused.Error
            : Result.Success();
    }
}

/// <summary>What an update does to a server.</summary>
/// <param name="Container">The server's container.</param>
/// <param name="DataFolder">The server's data folder, in the game data folder.</param>
/// <param name="World">The world's folder, in the game data folder.</param>
/// <param name="Steps">The steps, as the manifest gives them.</param>
/// <param name="WasRunning">Whether the server ran when the update began.</param>
public sealed record GameUpdatePlan(string Container, string DataFolder, string World, IReadOnlyList<GameStep> Steps, bool WasRunning);

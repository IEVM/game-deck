using GameDeck.Core.GameData;
using GameDeck.Core.Servers;

namespace GameDeck.Core.Backups;

/// <summary>
/// Backs up a server's world, the folder its manifest names, to every backup destination
/// that is not paused, as an operation of <see cref="ServerOperations"/>, so it never runs
/// alongside a start, a stop, an update, a restore or an upload of the same server. A
/// server that runs is stopped for it, so its game's files hold still, and started again;
/// one that was off stays off. It needs the Stop/Restart permission, as it stops and
/// starts the server. Who backs up learns only whether there are destinations, never
/// which.
/// </summary>
public sealed class ServerBackups(
    WorldAccess access,
    IGameFiles files,
    IBackupSettingsStore settings,
    ServerOperations operations,
    ServerBackupRun run)
{
    /// <summary>Whether there is a destination to back up to, so backing up can be offered.</summary>
    public async Task<bool> HaveDestinationsAsync(CancellationToken cancellationToken = default) =>
        await DestinationsAsync(cancellationToken) is { Succeeded: true, Value.Count: > 0 };

    /// <summary>Begins backing up the server's world and returns; <see cref="ServerOperations"/> tells how it goes.</summary>
    public async Task<Result> BackUpAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default)
    {
        var found = await access.FindAsync(actor, id, ServerPermissions.StopRestart, ServerBackupErrors.NotAllowed, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (user, server, world, _) = found.Value;
        var destinations = await DestinationsAsync(cancellationToken);
        if (!destinations.Succeeded)
        {
            return destinations.Error;
        }

        if (destinations.Value.Count == 0)
        {
            return ServerBackupErrors.NoDestinations;
        }

        if (!await files.FolderExistsAsync(world, cancellationToken))
        {
            return BackupErrors.NoFolder(world);
        }

        if (access.IsRunning(server) is not { } running)
        {
            return ServerBackupErrors.NotNow(server.Name);
        }

        var plan = new ServerBackupPlan(server.Id, server.ContainerName, world, destinations.Value, running);
        return operations.BeginWork(server, ServerOperation.BackUp, user, () => run.RunAsync(plan)) is { Succeeded: false } refused
            ? refused.Error
            : Result.Success();
    }

    // The destinations that are not paused, each with its repository: folders first, as
    // they are quickest, so the server is back soonest if a bucket is slow.
    private async Task<Result<IReadOnlyList<ServerBackupTarget>>> DestinationsAsync(CancellationToken cancellationToken)
    {
        if (!settings.KeepsSecrets)
        {
            return BackupDestinationErrors.NoSecretKey;
        }

        var loaded = await settings.LoadAsync(cancellationToken);
        if (!loaded.Succeeded)
        {
            return loaded.Error;
        }

        // The first destination brought the password, so without one there are none.
        if (loaded.Value is not { Password: { } password, Destinations: var destinations })
        {
            return Result.Success<IReadOnlyList<ServerBackupTarget>>([]);
        }

        return Result.Success<IReadOnlyList<ServerBackupTarget>>([.. destinations
            .Where(destination => !destination.Paused)
            .OrderBy(destination => destination.Location is FolderBackupLocation ? 0 : 1)
            .ThenBy(destination => destination.Name, StringComparer.OrdinalIgnoreCase)
            .Select(destination => new ServerBackupTarget(destination.Name, new BackupRepository(destination.Location, password)))]);
    }
}

/// <summary>A destination to back up to.</summary>
/// <param name="Name">Its name, as the owner gave it.</param>
/// <param name="Repository">Its repository, with the password.</param>
public sealed record ServerBackupTarget(string Name, BackupRepository Repository);

/// <summary>What backing up does to a server.</summary>
/// <param name="Server">The server.</param>
/// <param name="Container">Its container.</param>
/// <param name="World">Its world's folder, in the game data folder.</param>
/// <param name="Destinations">Where to back it up to, in turn.</param>
/// <param name="WasRunning">Whether the server ran when it began.</param>
public sealed record ServerBackupPlan(ServerId Server, string Container, string World, IReadOnlyList<ServerBackupTarget> Destinations, bool WasRunning);

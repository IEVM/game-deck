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
    BackupTargets targets,
    BackupRetentionPolicy retention,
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

        var (user, server, world, _, save) = found.Value;
        return await BeginAsync(server, world, save, BackupReason.ByHand, Requester.Of(user), cancellationToken);
    }

    /// <summary>Begins a backup the server's schedule asks for, as <see cref="BackUpAsync"/> does for a user.</summary>
    internal async Task<Result> BackUpOnScheduleAsync(ServerId id, Requester schedule, CancellationToken cancellationToken)
    {
        var located = await access.LocateAsync(id, cancellationToken);
        if (!located.Succeeded)
        {
            return located.Error;
        }

        var (server, world, _, save) = located.Value;
        return await BeginAsync(server, world, save, BackupReason.Scheduled, schedule, cancellationToken);
    }

    private async Task<Result> BeginAsync(Server server, string world, WorldSave? save, BackupReason reason, Requester requestedBy, CancellationToken cancellationToken)
    {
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

        var keep = await retention.CurrentAsync(cancellationToken);
        var plan = new ServerBackupPlan(server.Id, server.ContainerName, world, reason, destinations.Value, running, keep, save);
        return operations.BeginWork(server, ServerOperation.BackUp, requestedBy, () => run.RunAsync(plan)) is { Succeeded: false } refused
            ? refused.Error
            : Result.Success();
    }

    private Task<Result<IReadOnlyList<BackupTarget>>> DestinationsAsync(CancellationToken cancellationToken) =>
        targets.LoadAsync(withPaused: false, cancellationToken);
}

/// <summary>What backing up does to a server.</summary>
/// <param name="Server">The server.</param>
/// <param name="Container">Its container.</param>
/// <param name="World">Its world's folder, in the game data folder.</param>
/// <param name="Reason">Why it is backed up.</param>
/// <param name="Destinations">Where to back it up to, in turn.</param>
/// <param name="WasRunning">Whether the server ran when it began.</param>
/// <param name="Keep">Which of the server's backups the destinations keep after.</param>
/// <param name="Save">How to have the game hold its world still while it runs, instead of stopping it; null if there is none.</param>
public sealed record ServerBackupPlan(
    ServerId Server,
    string Container,
    string World,
    BackupReason Reason,
    IReadOnlyList<BackupTarget> Destinations,
    bool WasRunning,
    BackupRetention Keep,
    WorldSave? Save);

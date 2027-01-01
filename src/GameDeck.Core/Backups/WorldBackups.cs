using GameDeck.Core.Activity;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;

namespace GameDeck.Core.Backups;

/// <summary>
/// Shows a server's backups and puts one back as its world, as an operation of
/// <see cref="ServerOperations"/>, so it never runs alongside anything else on the same
/// server. The backup is restored into a hidden folder next to the world while the server
/// runs on; only then is the server stopped, the world swapped and the server started
/// again. One that was off stays off. The world it replaces becomes an undo point, so the
/// restore can be undone. A backup can also be downloaded as a zip while the server runs
/// on. All need the Files permission. Who restores learns only how many destinations hold
/// a backup, never which.
/// </summary>
public sealed class WorldBackups(
    WorldAccess access,
    IGameFiles files,
    IBackupStore backups,
    BackupTargets targets,
    ServerOperations operations,
    WorldBackupRun run,
    WorkFolders workFolders,
    IActivityLog activity,
    TimeProvider time)
{
    private const string Work = "restore";

    /// <summary>The server's backups, newest first, those of the same time in several destinations as one.</summary>
    public async Task<Result<WorldBackupList>> ListAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default)
    {
        var found = await access.FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var held = await FindAsync(id, cancellationToken);
        return held.Succeeded
            ? new WorldBackupList(held.Value.Destinations, held.Value.Unreachable, [.. held.Value.Backups.Select(backup => backup.Backup)])
            : held.Error;
    }

    /// <summary>Begins putting the backup back and returns; <see cref="ServerOperations"/> tells how it goes.</summary>
    /// <param name="actor">Who asks.</param>
    /// <param name="id">The server.</param>
    /// <param name="at">When the backup was made, as <see cref="ListAsync"/> gives it.</param>
    /// <param name="cancellationToken">Ends the checks before it begins.</param>
    public async Task<Result> RestoreAsync(Actor actor, ServerId id, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        var found = await access.FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (user, server, world, marker, _) = found.Value;
        if (access.IsRunning(server) is not { } running)
        {
            return WorldRestoreErrors.NotNow(server.Name);
        }

        // Before asking every destination, which can take a while.
        if (operations.Find(id) is { IsRunning: true } busy)
        {
            return ServerErrors.Busy(server.Name, busy.Operation);
        }

        var held = await FindAsync(id, cancellationToken);
        if (!held.Succeeded)
        {
            return held.Error;
        }

        if (held.Value.Backups.FirstOrDefault(backup => backup.Backup.At == at) is not { } chosen)
        {
            return WorldBackupErrors.NoBackup;
        }

        await workFolders.TakeLeftOversAwayAsync(world, Work, cancellationToken);
        var free = await files.FreeSpaceAsync(cancellationToken);
        if (chosen.Backup.Size > free - UndoPoints.Reserve)
        {
            return WorldBackupErrors.NoRoom(chosen.Backup.Size, free);
        }

        var plan = new WorldBackupPlan(server.ContainerName, world, marker, workFolders.Next(world, Work), chosen.Backup.At, chosen.Copies, running);
        return operations.BeginWork(server, ServerOperation.Restore, Requester.Of(user), () => run.RunAsync(plan)) is { Succeeded: false } refused
            ? refused.Error
            : Result.Success();
    }

    /// <summary>
    /// Finds a backup to download: the name its zip goes by, and how to write it. The
    /// server is left as it is.
    /// </summary>
    /// <param name="actor">Who asks.</param>
    /// <param name="id">The server.</param>
    /// <param name="at">When the backup was made, as <see cref="ListAsync"/> gives it.</param>
    /// <param name="cancellationToken">Ends the search.</param>
    public async Task<Result<WorldBackupDownload>> DownloadAsync(Actor actor, ServerId id, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        var found = await access.FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var held = await FindAsync(id, cancellationToken);
        if (!held.Succeeded)
        {
            return held.Error;
        }

        return held.Value.Backups.FirstOrDefault(backup => backup.Backup.At == at) is { } chosen
            ? new WorldBackupDownload(found.Value.User, found.Value.Server.Name, chosen.Backup, chosen.Copies, backups, activity, time)
            : WorldBackupErrors.NoBackup;
    }

    // Every destination's backups of the server, asked all at once, with those of the same
    // time taken as one, newest first. A destination that cannot be reached is counted.
    private async Task<Result<HeldBackups>> FindAsync(ServerId server, CancellationToken cancellationToken)
    {
        var loaded = await targets.LoadAsync(withPaused: true, cancellationToken);
        if (!loaded.Succeeded)
        {
            return loaded.Error;
        }

        var listed = await Task.WhenAll(loaded.Value.Select(async target => (Target: target, Listed: await backups.ListAsync(target.Repository, server, cancellationToken))));
        var copies = listed
            .Where(each => each.Listed.Succeeded)
            .SelectMany(each => each.Listed.Value.Select(snapshot => new BackupCopy(each.Target, snapshot)));
        IReadOnlyList<HeldBackup> held = [.. copies
            .GroupBy(copy => copy.Snapshot.At)
            .OrderByDescending(group => group.Key)
            .Select(group =>
            {
                IReadOnlyList<BackupCopy> all = [.. group];
                var first = all[0].Snapshot;
                return new HeldBackup(new WorldBackup(first.At, first.Reason, first.Size, all.Count), all);
            })];
        return new HeldBackups(loaded.Value.Count, listed.Count(each => !each.Listed.Succeeded), held);
    }

    private sealed record HeldBackups(int Destinations, int Unreachable, IReadOnlyList<HeldBackup> Backups);

    private sealed record HeldBackup(WorldBackup Backup, IReadOnlyList<BackupCopy> Copies);
}

/// <summary>A server's backups.</summary>
/// <param name="Destinations">How many backup destinations there are, paused ones too; with none, there are no backups to show.</param>
/// <param name="Unreachable">How many of them could not be reached, so their backups are not listed.</param>
/// <param name="Backups">The backups, newest first.</param>
public sealed record WorldBackupList(int Destinations, int Unreachable, IReadOnlyList<WorldBackup> Backups);

/// <summary>A backup of a server's world, in one destination or several.</summary>
/// <param name="At">When it was made, to the second; what it is known by.</param>
/// <param name="Reason">Why it was made.</param>
/// <param name="Size">How many bytes the world held.</param>
/// <param name="Copies">How many destinations hold it.</param>
public sealed record WorldBackup(DateTimeOffset At, BackupReason Reason, long Size, int Copies);

/// <summary>A backup as one destination holds it.</summary>
/// <param name="Target">The destination.</param>
/// <param name="Snapshot">The backup, as the destination's repository knows it.</param>
public sealed record BackupCopy(BackupTarget Target, BackupSnapshot Snapshot);

/// <summary>What putting a backup back does to a server.</summary>
/// <param name="Container">The server's container.</param>
/// <param name="World">The world's folder, in the game data folder.</param>
/// <param name="Marker">The file that shows a world is in a folder.</param>
/// <param name="Folder">The hidden folder next to the world the backup is restored into first.</param>
/// <param name="At">When the backup was made.</param>
/// <param name="Copies">The destinations that hold it, to try in turn, folders first.</param>
/// <param name="WasRunning">Whether the server ran when it began.</param>
public sealed record WorldBackupPlan(string Container, string World, string Marker, string Folder, DateTimeOffset At, IReadOnlyList<BackupCopy> Copies, bool WasRunning);

using System.Globalization;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Backups;

/// <summary>
/// Puts a backup back as a server's world, after the request that began it has ended, so
/// it uses nothing of that request. It restores the backup next to the world while the
/// server runs on, from the first destination that gives it, and only then stops the
/// server, swaps the folders and starts it again. If the swap fails, the world is as it
/// was, and a server that ran is started again. The folder it restored into is taken away
/// however it goes.
/// </summary>
public sealed partial class WorldBackupRun(
    IContainerRuntime runtime,
    IGameFiles files,
    IBackupStore backups,
    UndoPoints undoPoints,
    ILogger<WorldBackupRun> logger)
{
    /// <summary>Puts it back; how it went, with a note for the activity log.</summary>
    internal async Task<Result<string?>> RunAsync(WorldBackupPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        try
        {
            return await PutBackAsync(plan);
        }
        finally
        {
            if (await files.FolderExistsAsync(plan.Folder, CancellationToken.None))
            {
                await files.DeleteFolderAsync(plan.Folder, CancellationToken.None);
            }
        }
    }

    private async Task<Result<string?>> PutBackAsync(WorldBackupPlan plan)
    {
        var fetched = await FetchAsync(plan);
        if (!fetched.Succeeded)
        {
            return fetched.Error;
        }

        if (!await files.HasFileAsync(plan.Folder, plan.Marker, CancellationToken.None))
        {
            return WorldBackupErrors.NoWorld(plan.Marker);
        }

        if (plan.WasRunning)
        {
            var stopped = await runtime.StopAsync(plan.Container, CancellationToken.None);
            if (!stopped.Succeeded)
            {
                return WorldRestoreErrors.NotStopped(stopped.Error);
            }
        }

        Result<UndoPoint?> replaced;
        try
        {
            replaced = await undoPoints.ReplaceAsync(plan.World, plan.Folder, CancellationToken.None);
        }
        catch (Exception exception)
        {
            LogReplaceFailed(logger, exception, plan.Container);
            replaced = Broke;
        }

        if (!replaced.Succeeded)
        {
            return WorldBackupErrors.NotPutInPlace(replaced.Error, await AfterAsync(plan));
        }

        var before = replaced.Value?.Folder;
        if (plan.WasRunning)
        {
            var started = await runtime.StartAsync(plan.Container, CancellationToken.None);
            if (!started.Succeeded)
            {
                return WorldBackupErrors.NotStarted(started.Error, before);
            }
        }

        var backup = $"put back the backup of {plan.At.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC from {fetched.Value}";
        return before is null
            ? $"{backup}; there was no world before"
            : $"{backup}; the world before is undo point {before}";
    }

    // The backup, next to the world, from the first destination that gives it; which one did.
    private async Task<Result<string>> FetchAsync(WorldBackupPlan plan)
    {
        List<(string, Error)> failures = [];
        foreach (var copy in plan.Copies)
        {
            Result restored;
            try
            {
                restored = await backups.RestoreAsync(copy.Target.Repository, copy.Snapshot, plan.Folder, CancellationToken.None);
            }
            catch (Exception exception)
            {
                LogRestoreFailed(logger, exception, copy.Target.Repository);
                restored = Broke;
            }

            if (restored.Succeeded)
            {
                return copy.Target.Name;
            }

            failures.Add((copy.Target.Name, restored.Error));
        }

        return WorldBackupErrors.NotFetched(failures);
    }

    // What becomes of the server after the swap failed: one that ran is started again, so its
    // players are not left without it.
    private async Task<string> AfterAsync(WorldBackupPlan plan)
    {
        if (!plan.WasRunning)
        {
            return "It stays off.";
        }

        try
        {
            var started = await runtime.StartAsync(plan.Container, CancellationToken.None);
            return started.Succeeded ? "It was started again." : $"Starting it again failed too: {started.Error.Message}";
        }
        catch (Exception exception)
        {
            LogRestartFailed(logger, exception, plan.Container);
            return "Starting it again failed too; the panel's log has the details.";
        }
    }

    private static Error Broke { get; } = new("world-backups.broke", "something went wrong that the panel's log has the details of.");

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not restore a backup from {Repository}")]
    private static partial void LogRestoreFailed(ILogger logger, Exception exception, BackupRepository repository);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not put a backup in place as the world of {Container}")]
    private static partial void LogReplaceFailed(ILogger logger, Exception exception, string container);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not start {Container} again after putting a backup in place failed")]
    private static partial void LogRestartFailed(ILogger logger, Exception exception, string container);
}

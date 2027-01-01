using GameDeck.Core.Backups;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.GameData;

/// <summary>
/// Runs the steps of a game update, in order, after the request that began it has ended,
/// so it uses nothing of that request. After the first stop it keeps an undo point of the
/// world and backs it up to the destinations; if none got the backup, it goes no further.
/// It stops at the first step that fails, and starts a server it stopped again if the
/// server ran before; the undo point and the backup stay either way. At the end, the
/// destinations that got the backup forget the server's backups the policy does not keep.
/// </summary>
public sealed partial class GameUpdateRun(
    IContainerRuntime runtime,
    IGameFiles files,
    UndoPoints undoPoints,
    DestinationBackups backups,
    TimeProvider time,
    ILogger<GameUpdateRun> logger)
{
    /// <summary>Runs the update; how it went, with a note for the activity log.</summary>
    internal async Task<Result<string?>> RunAsync(GameUpdatePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var run = new Progress(plan);
        var done = await RunStepsAsync(run);
        if (run.Backups is not { MadeTo.Count: > 0 } made)
        {
            return done;
        }

        var forgetting = await backups.ForgetAsync(plan.Server, made, plan.Backup!.Keep);
        return done.Succeeded ? forgetting.AddTo(done.Value ?? "") : forgetting.AddTo(done.Error);
    }

    private async Task<Result<string?>> RunStepsAsync(Progress run)
    {
        var plan = run.Plan;
        for (var index = 0; index < plan.Steps.Count; index++)
        {
            var step = plan.Steps[index];
            Result done;
            try
            {
                done = await RunAsync(run, step);
            }
            catch (Exception exception)
            {
                LogStepFailed(logger, exception, step.Describe(), plan.Container);
                done = new Error("game-updates.broke", "something went wrong that the panel's log has the details of.");
            }

            if (!done.Succeeded && run.Backups is { MadeTo.Count: 0 })
            {
                return GameUpdateErrors.NotBackedUp(done.Error, await AfterAsync(run));
            }

            if (!done.Succeeded)
            {
                return GameUpdateErrors.StepFailed(index + 1, step, done.Error, await AfterAsync(run), run.UndoPoint?.Folder);
            }
        }

        return run.Notes.Count == 0 ? null : string.Join("; ", run.Notes);
    }

    private Task<Result> RunAsync(Progress run, GameStep step) => step.Kind switch
    {
        GameStepKind.Stop => StopAsync(run),
        GameStepKind.Start => StartAsync(run),
        GameStepKind.Delete => DeleteAsync(run, step.Text!),
        _ => WaitForLogAsync(run, step.Text!),
    };

    // Stopping one that is off does nothing. The first stop keeps an undo point, and a backup,
    // of the world there is: a game that has not saved one yet has nothing to keep.
    private async Task<Result> StopAsync(Progress run)
    {
        var stopped = await runtime.StopAsync(run.Plan.Container, CancellationToken.None);
        if (!stopped.Succeeded)
        {
            return stopped;
        }

        run.IsRunning = false;
        if (run.HasStopped)
        {
            return Result.Success();
        }

        run.HasStopped = true;
        if (!await files.FolderExistsAsync(run.Plan.World, CancellationToken.None))
        {
            run.Notes.Add($"no world in {run.Plan.World} to keep");
            return Result.Success();
        }

        var point = await undoPoints.CopyAsync(run.Plan.World, CancellationToken.None);
        if (!point.Succeeded)
        {
            return point.Error;
        }

        run.UndoPoint = point.Value;
        run.Notes.Add($"undo point {point.Value.Folder}");
        return await BackUpAsync(run);
    }

    // Without a destination, the undo point is all there is.
    private async Task<Result> BackUpAsync(Progress run)
    {
        if (run.Plan.Backup is not { } backup)
        {
            run.Notes.Add("no backup, as there is no backup destination");
            return Result.Success();
        }

        var request = new BackupRequest(run.Plan.Server, run.Plan.World, BackupReason.BeforeUpdate, time.GetUtcNow());
        var made = await backups.BackUpAsync(request, backup.Destinations);
        run.Backups = made;
        if (made.MadeTo.Count == 0)
        {
            return ServerBackupErrors.Failed(made.Failures, [], "");
        }

        run.Notes.Add($"backed up {made.Note}");
        run.Notes.AddRange(made.Failures.Select(failure => $"backing up to {failure.Destination} failed: {failure.Reason.Message.TrimEnd('.')}"));
        return Result.Success();
    }

    // A server that was off stays off.
    private async Task<Result> StartAsync(Progress run)
    {
        if (!run.Plan.WasRunning)
        {
            return Result.Success();
        }

        run.StartedAt = time.GetUtcNow();
        var started = await runtime.StartAsync(run.Plan.Container, CancellationToken.None);
        run.IsRunning = started.Succeeded;
        return started;
    }

    // The pattern names files in the data folder: a folder in it, then a file name.
    private async Task<Result> DeleteAsync(Progress run, string pattern)
    {
        var slash = pattern.LastIndexOf('/');
        var folder = slash < 0 ? run.Plan.DataFolder : $"{run.Plan.DataFolder}/{pattern[..slash]}";
        var deleted = await files.DeleteFilesAsync(folder, pattern[(slash + 1)..], CancellationToken.None);

        // No folder, no files to delete.
        if (!deleted.Succeeded && deleted.Error.Code != GameDataErrors.FolderMissing(folder).Code)
        {
            return deleted.Error;
        }

        run.Notes.Add((deleted.Succeeded ? deleted.Value : 0) switch
        {
            0 => $"no files {pattern} to delete",
            1 => $"deleted 1 file {pattern}",
            var number => $"deleted {number} files {pattern}",
        });
        return Result.Success();
    }

    // Only the lines since the server started count, not those of the last time it ran.
    private async Task<Result> WaitForLogAsync(Progress run, string text)
    {
        if (run.StartedAt is not { } since)
        {
            return Result.Success();
        }

        using var waiting = new CancellationTokenSource(GameUpdates.LogWait, time);
        var lines = await runtime.FollowLogsSinceAsync(run.Plan.Container, since, waiting.Token);
        if (!lines.Succeeded)
        {
            return lines.Error;
        }

        try
        {
            await foreach (var line in lines.Value.WithCancellation(waiting.Token))
            {
                if (line.Contains(text, StringComparison.Ordinal))
                {
                    return Result.Success();
                }
            }
        }
        catch (OperationCanceledException) when (waiting.IsCancellationRequested)
        {
            return GameUpdateErrors.NotSeen(text, GameUpdates.LogWait);
        }

        run.IsRunning = false;
        return GameUpdateErrors.StoppedFirst(text);
    }

    // What becomes of the server after a step failed: one that ran before and was stopped
    // is started again, so its players are not left without it.
    private async Task<string> AfterAsync(Progress run)
    {
        if (!run.Plan.WasRunning)
        {
            return "It stays off.";
        }

        if (run.IsRunning)
        {
            return "It runs on.";
        }

        try
        {
            var started = await runtime.StartAsync(run.Plan.Container, CancellationToken.None);
            return started.Succeeded ? "It was started again." : $"Starting it again failed too: {started.Error.Message}";
        }
        catch (Exception exception)
        {
            LogRestartFailed(logger, exception, run.Plan.Container);
            return "Starting it again failed too; the panel's log has the details.";
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The update step '{Step}' of {Container} failed")]
    private static partial void LogStepFailed(ILogger logger, Exception exception, string step, string container);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not start {Container} again after its update failed")]
    private static partial void LogRestartFailed(ILogger logger, Exception exception, string container);

    // Where an update has got to.
    private sealed class Progress(GameUpdatePlan plan)
    {
        public GameUpdatePlan Plan { get; } = plan;

        public bool IsRunning { get; set; } = plan.WasRunning;

        public bool HasStopped { get; set; }

        public DateTimeOffset? StartedAt { get; set; }

        public UndoPoint? UndoPoint { get; set; }

        /// <summary>How the backup after the first stop went; null before it, or without a destination.</summary>
        public BackupsMade? Backups { get; set; }

        public List<string> Notes { get; } = [];
    }
}

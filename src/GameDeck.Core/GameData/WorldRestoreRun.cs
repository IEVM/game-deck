using GameDeck.Core.Containers;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.GameData;

/// <summary>
/// Puts an undo point back as a server's world, after the request that began it has ended,
/// so it uses nothing of that request: it stops the server if it runs, swaps the folders,
/// and starts it again. If the swap fails, the world is as it was, and a server that ran is
/// started again.
/// </summary>
public sealed partial class WorldRestoreRun(IContainerRuntime runtime, UndoPoints undoPoints, ILogger<WorldRestoreRun> logger)
{
    /// <summary>Puts it back; how it went, with a note for the activity log.</summary>
    internal async Task<Result<string?>> RunAsync(WorldRestorePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.WasRunning)
        {
            var stopped = await runtime.StopAsync(plan.Container, CancellationToken.None);
            if (!stopped.Succeeded)
            {
                return WorldRestoreErrors.NotStopped(stopped.Error);
            }
        }

        Result<UndoPoint?> restored;
        try
        {
            restored = await undoPoints.RestoreAsync(plan.World, plan.Point, CancellationToken.None);
        }
        catch (Exception exception)
        {
            LogRestoreFailed(logger, exception, plan.Point, plan.Container);
            restored = new Error("world-restores.broke", "something went wrong that the panel's log has the details of.");
        }

        if (!restored.Succeeded)
        {
            return WorldRestoreErrors.NotPutBack(plan.Point, restored.Error, await AfterAsync(plan));
        }

        var before = restored.Value?.Folder;
        if (plan.WasRunning)
        {
            var started = await runtime.StartAsync(plan.Container, CancellationToken.None);
            if (!started.Succeeded)
            {
                return WorldRestoreErrors.NotStarted(plan.Point, started.Error, before);
            }
        }

        return before is null
            ? $"put back {plan.Point}; there was no world before"
            : $"put back {plan.Point}; the world before is undo point {before}";
    }

    // What becomes of the server after the swap failed: one that ran is started again, so its
    // players are not left without it.
    private async Task<string> AfterAsync(WorldRestorePlan plan)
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not put back the undo point {Point} of {Container}")]
    private static partial void LogRestoreFailed(ILogger logger, Exception exception, string point, string container);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not start {Container} again after putting back its world failed")]
    private static partial void LogRestartFailed(ILogger logger, Exception exception, string container);
}

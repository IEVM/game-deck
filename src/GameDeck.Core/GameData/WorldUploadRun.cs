using System.Globalization;
using GameDeck.Core.Containers;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.GameData;

/// <summary>
/// Puts an uploaded world in place, after the request that brought it has ended, so it uses
/// nothing of that request. It unpacks and checks the zip while the server runs on, and
/// only then stops it, swaps the worlds and starts it again. If the swap fails, the world
/// is as it was, and a server that ran is started again. The upload's folder is taken away
/// however it goes.
/// </summary>
public sealed partial class WorldUploadRun(
    IContainerRuntime runtime,
    IGameFiles files,
    UndoPoints undoPoints,
    WorldUploadLimits limits,
    ILogger<WorldUploadRun> logger)
{
    /// <summary>Puts it in place; how it went, with a note for the activity log.</summary>
    internal async Task<Result<string?>> RunAsync(WorldUploadPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        try
        {
            return await PutInPlaceAsync(plan);
        }
        finally
        {
            await files.DeleteFolderAsync(plan.Folder, CancellationToken.None);
        }
    }

    private async Task<Result<string?>> PutInPlaceAsync(WorldUploadPlan plan)
    {
        var free = await files.FreeSpaceAsync(CancellationToken.None);
        var unpacked = await WorldZip.UnpackAsync(files, $"{plan.Folder}/{WorldUploadPlan.ZipName}", plan.Unpacked, limits, free, CancellationToken.None);
        if (!unpacked.Succeeded)
        {
            return WorldUploadErrors.NotTaken(unpacked.Error);
        }

        var found = await WorldZip.FindWorldAsync(files, plan.Unpacked, plan.Marker, CancellationToken.None);
        if (!found.Succeeded)
        {
            return WorldUploadErrors.NotTaken(found.Error);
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
            replaced = await undoPoints.ReplaceAsync(plan.World, found.Value, CancellationToken.None);
        }
        catch (Exception exception)
        {
            LogReplaceFailed(logger, exception, plan.Container);
            replaced = new Error("world-uploads.broke", "something went wrong that the panel's log has the details of.");
        }

        if (!replaced.Succeeded)
        {
            return WorldUploadErrors.NotPutInPlace(replaced.Error, await AfterAsync(plan));
        }

        var before = replaced.Value?.Folder;
        if (plan.WasRunning)
        {
            var started = await runtime.StartAsync(plan.Container, CancellationToken.None);
            if (!started.Succeeded)
            {
                return WorldUploadErrors.NotStarted(started.Error, before);
            }
        }

        var size = unpacked.Value.Bytes < MemorySize.FromMebibytes(1).Bytes ? "less than 1 MiB" : new MemorySize(unpacked.Value.Bytes).ToString();
        var count = unpacked.Value.Files == 1 ? "1 file" : string.Create(CultureInfo.InvariantCulture, $"{unpacked.Value.Files:N0} files");
        return before is null
            ? $"{count}, {size}; there was no world before"
            : $"{count}, {size}; the world before is undo point {before}";
    }

    // What becomes of the server after the swap failed: one that ran is started again, so its
    // players are not left without it.
    private async Task<string> AfterAsync(WorldUploadPlan plan)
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not put the uploaded world of {Container} in place")]
    private static partial void LogReplaceFailed(ILogger logger, Exception exception, string container);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not start {Container} again after putting its uploaded world in place failed")]
    private static partial void LogRestartFailed(ILogger logger, Exception exception, string container);
}

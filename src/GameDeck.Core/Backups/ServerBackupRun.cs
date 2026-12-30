using GameDeck.Core.Containers;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Backups;

/// <summary>
/// Backs up a server's world, after the request that began it has ended, so it uses nothing
/// of that request: it stops the server if it runs, backs up the world to each destination
/// in turn, and starts it again. A destination that fails does not keep the others from
/// their backup, and a server that ran is started again however the backups went.
/// </summary>
public sealed partial class ServerBackupRun(
    IContainerRuntime runtime,
    IBackupStore backups,
    TimeProvider time,
    ILogger<ServerBackupRun> logger)
{
    /// <summary>Backs it up; how it went, with a note for the activity log.</summary>
    internal async Task<Result<string?>> RunAsync(ServerBackupPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.WasRunning)
        {
            var stopped = await runtime.StopAsync(plan.Container, CancellationToken.None);
            if (!stopped.Succeeded)
            {
                return ServerBackupErrors.NotStopped(stopped.Error);
            }
        }

        // One time for all of them, as they all hold the world as it is now.
        var request = new BackupRequest(plan.Server, plan.World, BackupReason.ByHand, time.GetUtcNow());
        List<string> madeTo = [];
        List<(string, Error)> failures = [];
        long? size = null;
        foreach (var target in plan.Destinations)
        {
            var made = await BackUpAsync(target, request);
            if (made.Succeeded)
            {
                madeTo.Add(target.Name);
                size ??= made.Value.Size;
            }
            else
            {
                failures.Add((target.Name, made.Error));
            }
        }

        var started = plan.WasRunning ? await StartAgainAsync(plan) : Result.Success();
        if (failures.Count > 0)
        {
            var after = !plan.WasRunning ? ""
                : started.Succeeded ? "It was started again."
                : $"Starting it again failed too: {started.Error.Message}";
            return ServerBackupErrors.Failed(failures, madeTo, after);
        }

        return started.Succeeded
            ? $"{new MemorySize(size ?? 0)} to {ServerBackupErrors.List(madeTo)}"
            : ServerBackupErrors.NotStarted(madeTo, started.Error);
    }

    private async Task<Result<BackupSnapshot>> BackUpAsync(ServerBackupTarget target, BackupRequest request)
    {
        try
        {
            return await backups.BackUpAsync(target.Repository, request, CancellationToken.None);
        }
        catch (Exception exception)
        {
            LogBackupFailed(logger, exception, request.Folder, target.Repository);
            return new Error("server-backups.broke", "something went wrong that the panel's log has the details of.");
        }
    }

    // A server that ran is started again, so its players are not left without it.
    private async Task<Result> StartAgainAsync(ServerBackupPlan plan)
    {
        try
        {
            return await runtime.StartAsync(plan.Container, CancellationToken.None);
        }
        catch (Exception exception)
        {
            LogStartFailed(logger, exception, plan.Container);
            return new Error("server-backups.broke", "something went wrong that the panel's log has the details of.");
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not back up {Folder} to {Repository}")]
    private static partial void LogBackupFailed(ILogger logger, Exception exception, string folder, BackupRepository repository);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not start {Container} again after backing up its world")]
    private static partial void LogStartFailed(ILogger logger, Exception exception, string container);
}

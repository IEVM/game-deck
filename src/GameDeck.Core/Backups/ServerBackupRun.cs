using GameDeck.Core.Containers;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Backups;

/// <summary>
/// Backs up a server's world, after the request that began it has ended, so it uses nothing
/// of that request: it stops the server if it runs, backs up the world to each destination
/// in turn, and starts it again. A destination that fails does not keep the others from
/// their backup, and a server that ran is started again however the backups went. Then each
/// destination that got the backup forgets the server's backups the retention policy does
/// not keep; how that went is only noted, as the backup is made whatever it says.
/// </summary>
public sealed partial class ServerBackupRun(
    IContainerRuntime runtime,
    DestinationBackups destinations,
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
        var request = new BackupRequest(plan.Server, plan.World, plan.Reason, time.GetUtcNow());
        var made = await destinations.BackUpAsync(request, plan.Destinations);
        var started = plan.WasRunning ? await StartAgainAsync(plan) : Result.Success();
        var forgetting = await destinations.ForgetAsync(plan.Server, made, plan.Keep);
        if (made.Failures.Count > 0)
        {
            var after = !plan.WasRunning ? ""
                : started.Succeeded ? "It was started again."
                : $"Starting it again failed too: {started.Error.Message}";
            return forgetting.AddTo(ServerBackupErrors.Failed(made.Failures, made.Names, after));
        }

        if (!started.Succeeded)
        {
            return forgetting.AddTo(ServerBackupErrors.NotStarted(made.Names, started.Error));
        }

        return forgetting.AddTo(made.Note);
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not start {Container} again after backing up its world")]
    private static partial void LogStartFailed(ILogger logger, Exception exception, string container);
}

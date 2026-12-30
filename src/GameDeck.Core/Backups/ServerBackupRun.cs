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
        List<BackupTarget> madeTo = [];
        List<(string, Error)> failures = [];
        long? size = null;
        foreach (var target in plan.Destinations)
        {
            var made = await BackUpAsync(target, request);
            if (made.Succeeded)
            {
                madeTo.Add(target);
                size ??= made.Value.Size;
            }
            else
            {
                failures.Add((target.Name, made.Error));
            }
        }

        var started = plan.WasRunning ? await StartAgainAsync(plan) : Result.Success();
        var (forgot, notForgotten) = await ForgetAsync(plan, madeTo);
        var names = madeTo.ConvertAll(target => target.Name);
        if (failures.Count > 0)
        {
            var after = !plan.WasRunning ? ""
                : started.Succeeded ? "It was started again."
                : $"Starting it again failed too: {started.Error.Message}";
            return Noting(ServerBackupErrors.Failed(failures, names, after), forgot, notForgotten);
        }

        if (!started.Succeeded)
        {
            return Noting(ServerBackupErrors.NotStarted(names, started.Error), forgot, notForgotten);
        }

        var note = $"{new MemorySize(size ?? 0)} to {ServerBackupErrors.List(names)}";
        note = forgot.Length == 0 ? note : $"{note}; {forgot}";
        return notForgotten.Length == 0 ? note : $"{note}. {notForgotten}";
    }

    // What forgetting said goes with the details, which only the owner sees.
    private static Error Noting(Error failed, string forgot, string notForgotten)
    {
        var forgetting = string.Join(" ", new[] { forgot.Length == 0 ? "" : $"F{forgot[1..]}.", notForgotten }.Where(part => part.Length > 0));
        return forgetting.Length == 0 ? failed : failed with { Details = $"{failed.Details} {forgetting}" };
    }

    /// <summary>
    /// Has each destination that got the backup forget the backups the policy does not keep;
    /// how many each forgot, as "forgot 2 old backups in A, 1 in B", and why some could not,
    /// as sentences. Either is empty if there is nothing to say.
    /// </summary>
    private async Task<(string Forgot, string NotForgotten)> ForgetAsync(ServerBackupPlan plan, List<BackupTarget> madeTo)
    {
        List<string> counts = [];
        List<string> failures = [];
        foreach (var target in madeTo)
        {
            var forgotten = await ForgetAsync(target, plan);
            if (!forgotten.Succeeded)
            {
                failures.Add(forgotten.Error.Message);
            }
            else if (forgotten.Value > 0)
            {
                var what = counts.Count > 0 ? "" : forgotten.Value == 1 ? " old backup" : " old backups";
                counts.Add($"{forgotten.Value}{what} in {target.Name}");
            }
        }

        return (counts.Count == 0 ? "" : $"forgot {string.Join(", ", counts)}", string.Join(" ", failures));
    }

    private async Task<Result<int>> ForgetAsync(BackupTarget target, ServerBackupPlan plan)
    {
        try
        {
            return await backups.ForgetAsync(target.Repository, plan.Server, plan.Keep, CancellationToken.None);
        }
        catch (Exception exception)
        {
            LogForgetFailed(logger, exception, target.Repository);
            return BackupErrors.NotForgotten(target.Repository.Location, "something went wrong that the panel's log has the details of.");
        }
    }

    private async Task<Result<BackupSnapshot>> BackUpAsync(BackupTarget target, BackupRequest request)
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

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not forget old backups in {Repository}")]
    private static partial void LogForgetFailed(ILogger logger, Exception exception, BackupRepository repository);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not start {Container} again after backing up its world")]
    private static partial void LogStartFailed(ILogger logger, Exception exception, string container);
}

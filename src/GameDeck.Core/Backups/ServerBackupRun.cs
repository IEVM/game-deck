using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Backups;

/// <summary>
/// Backs up a server's world, after the request that began it has ended, so it uses nothing
/// of that request. A running server whose game can hold its world still
/// (<see cref="WorldSaves"/>) is told to, and runs on; if that does not work, or the game
/// cannot, it is stopped and started again after, as the activity log says. The world is
/// backed up to each destination in turn; one that fails does not keep the others from their
/// backup, and the server runs again however the backups went. A game told to hold still
/// that does not save again after is restarted, so it does. Then each destination that got
/// the backup forgets the server's backups the retention policy does not keep; how that went
/// is only noted, as the backup is made whatever it says.
/// </summary>
public sealed partial class ServerBackupRun(
    IContainerRuntime runtime,
    DestinationBackups destinations,
    WorldSaves saves,
    TimeProvider time,
    ILogger<ServerBackupRun> logger)
{
    /// <summary>Backs it up; how it went, with a note for the activity log.</summary>
    internal async Task<Result<string?>> RunAsync(ServerBackupPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var (held, notHeld) = await HoldAsync(plan);
        if (plan.WasRunning && held is null)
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
        var (started, notSaving) = held is { } address ? await ReleaseAsync(plan, address)
            : plan.WasRunning ? (await StartAgainAsync(plan), null)
            : (Result.Success(), null);
        var forgetting = await destinations.ForgetAsync(plan.Server, made, plan.Keep);
        if (made.Failures.Count > 0)
        {
            var after = !plan.WasRunning ? ""
                : !started.Succeeded ? $"Starting it again failed too: {started.Error.Message}"
                : notSaving is not null ? $"It ran on, and was restarted after, as it did not save again: {notSaving}"
                : held is not null ? "It ran on."
                : "It was started again.";
            return forgetting.AddTo(ServerBackupErrors.Failed(made.Failures, made.Names, after));
        }

        if (!started.Succeeded)
        {
            return forgetting.AddTo(ServerBackupErrors.NotStarted(made.Names, started.Error));
        }

        var note = forgetting.AddTo(held is null ? made.Note : $"{made.Note}, while it ran");
        return notSaving is not null ? $"{note}. It was restarted after, as it did not save again: {notSaving}"
            : notHeld is not null ? $"{note}. It was stopped for it, as it could not be told to save: {notHeld}"
            : note;
    }

    // Only a running server of a game that can hold still; why not, if it should have.
    private async Task<(RconAddress? Held, string? NotHeld)> HoldAsync(ServerBackupPlan plan)
    {
        if (!plan.WasRunning || plan.Save is not { } save)
        {
            return (null, null);
        }

        try
        {
            var held = await saves.HoldAsync(plan.Container, save, CancellationToken.None);
            return held.Succeeded ? (held.Value, null) : (null, held.Error.Message);
        }
        catch (Exception exception)
        {
            LogHoldFailed(logger, exception, plan.Container);
            return (null, "something went wrong that the panel's log has the details of.");
        }
    }

    // A game that does not save again is restarted, which it does after.
    private async Task<(Result Started, string? NotSaving)> ReleaseAsync(ServerBackupPlan plan, RconAddress address)
    {
        string reason;
        try
        {
            var released = await saves.ReleaseAsync(address, CancellationToken.None);
            if (released.Succeeded)
            {
                return (Result.Success(), null);
            }

            reason = released.Error.Message;
        }
        catch (Exception exception)
        {
            LogReleaseFailed(logger, exception, plan.Container);
            reason = "something went wrong that the panel's log has the details of.";
        }

        try
        {
            return (await runtime.RestartAsync(plan.Container, CancellationToken.None), reason);
        }
        catch (Exception exception)
        {
            LogStartFailed(logger, exception, plan.Container);
            return (new Error("server-backups.broke", "something went wrong that the panel's log has the details of."), reason);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not tell {Container} to hold its world still; it is stopped for the backup instead")]
    private static partial void LogHoldFailed(ILogger logger, Exception exception, string container);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not tell {Container} to save again after its backup; it is restarted instead")]
    private static partial void LogReleaseFailed(ILogger logger, Exception exception, string container);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not start {Container} again after backing up its world")]
    private static partial void LogStartFailed(ILogger logger, Exception exception, string container);
}

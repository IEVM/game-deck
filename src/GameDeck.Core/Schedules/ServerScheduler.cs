using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Servers;
using GameDeck.Core.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Schedules;

/// <summary>
/// Carries out the servers' schedules while the panel runs. In each hour of a server's
/// schedule on the host's clock (the hour after, on the night the clocks go forward over
/// it), it backs the server up or restarts it, once, also when the panel restarts during
/// the hour. While something else runs on the server, or its container is restarting, it
/// tries again every <see cref="Tick"/> of the hour. The activity log says how a job that
/// began went, as the schedule's, and that one failed which was refused, or could not
/// begin before its hour was over.
/// </summary>
public sealed partial class ServerScheduler(
    IServiceScopeFactory scopes,
    IServerStore servers,
    IServerScheduleStore schedules,
    IActivityLog activity,
    TimeProvider time,
    ILogger<ServerScheduler> logger)
{
    /// <summary>How often the schedules are looked at.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    /// <summary>The name the activity log gives it, as it gives the update schedule.</summary>
    public const string ActorName = UpdateScheduler.ActorName;

    // The jobs that have waited in their hour so far, with the last reason.
    private readonly Dictionary<Job, Waiting> _waiting = [];
    private bool _failing;

    /// <summary>Looks at the schedules every <see cref="Tick"/> until cancelled, starting at once.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                await TickAsync(cancellationToken);
                _failing = false;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Logged once until a tick works again, not every minute.
                if (!_failing)
                {
                    LogTickFailed(logger, exception);
                    _failing = true;
                }
            }

            try
            {
                await Task.Delay(Tick, time, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>What <see cref="RunAsync"/> does every <see cref="Tick"/>: runs the jobs of the hour not yet run.</summary>
    public async Task TickAsync(CancellationToken cancellationToken = default)
    {
        var local = time.GetLocalNow().DateTime;
        var hour = local.Date.AddHours(local.Hour);
        await GiveUpAsync(hour, cancellationToken);

        var scheduled = await schedules.ListAsync(cancellationToken);
        if (scheduled.Count == 0)
        {
            return;
        }

        var names = (await servers.ListAsync(cancellationToken)).ToDictionary(server => server.Id, server => server.Name);
        var zone = time.LocalTimeZone;
        var today = DateOnly.FromDateTime(local);
        foreach (var server in scheduled)
        {
            // Removed just now, with its schedule.
            if (!names.TryGetValue(server.Server, out var name))
            {
                continue;
            }

            var schedule = server.Schedule;
            if (schedule.BackupHours.Any(backup => zone.RunHourOn(today, backup) == local.Hour))
            {
                await RunJobAsync(server, new Job(server.Server, ScheduledJob.BackUp, hour), name, cancellationToken);
            }

            if (schedule.RestartHour is { } restart && zone.RunHourOn(today, restart) == local.Hour)
            {
                await RunJobAsync(server, new Job(server.Server, ScheduledJob.Restart, hour), name, cancellationToken);
            }
        }
    }

    private async Task RunJobAsync(ScheduledServer server, Job job, string name, CancellationToken cancellationToken)
    {
        if (server.LastRan(job.Kind) == job.Hour)
        {
            return;
        }

        Result begun;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var schedule = Requester.System(ActorName);
            begun = job.Kind == ScheduledJob.BackUp
                ? await scope.ServiceProvider.GetRequiredService<ServerBackups>().BackUpOnScheduleAsync(job.Server, schedule, cancellationToken)
                : await scope.ServiceProvider.GetRequiredService<ServerControl>().RestartOnScheduleAsync(job.Server, schedule, cancellationToken);
        }

        if (begun.Error is { Code: ServerErrors.BusyCode or ServerBackupErrors.NotNowCode } wait)
        {
            _waiting[job] = new Waiting(name, wait);
            return;
        }

        // Before it is logged, so a log that fails does not run it again.
        _waiting.Remove(job);
        await schedules.SetRanAsync(job.Server, job.Kind, job.Hour, cancellationToken);
        if (begun.Error is { } refused)
        {
            await RecordFailedAsync(job, name, refused, cancellationToken);
        }
    }

    /// <summary>Logs the jobs that waited until their hour was over as failed, with why they waited.</summary>
    private async Task GiveUpAsync(DateTime hour, CancellationToken cancellationToken)
    {
        foreach (var (job, waited) in _waiting.Where(waiting => waiting.Key.Hour != hour).ToList())
        {
            _waiting.Remove(job);
            await RecordFailedAsync(job, waited.Server, waited.Reason, cancellationToken);
        }
    }

    private async Task RecordFailedAsync(Job job, string server, Error reason, CancellationToken cancellationToken)
    {
        var action = job.Kind == ScheduledJob.BackUp ? ActivityAction.ServerBackupFailed : ActivityAction.ServerRestartFailed;
        await activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), action, null, ActorName, server, reason.Details ?? reason.Message),
            cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The server schedules could not do their work; they try again in a minute")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);

    /// <summary>A job of a server's schedule, in the hour on the host's clock it is run in.</summary>
    private sealed record Job(ServerId Server, ScheduledJob Kind, DateTime Hour);

    private sealed record Waiting(string Server, Error Reason);
}

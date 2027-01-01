using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Core.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Schedules;

/// <summary>
/// Carries out the servers' schedules while the panel runs. In each hour of a server's
/// schedule on the host's clock (the hour after, on the night the clocks go forward over
/// it), it updates the server's game, backs it up or restarts it, once, also when the panel
/// restarts during the hour. A job that begins stands in for the smaller ones of its hour:
/// an update backs the world up and restarts the server, and a backup stops and starts it.
/// While something else runs on the server, or its container is restarting, it tries again
/// every <see cref="Tick"/> of the hour. The activity log says how a job that began went, as
/// the schedule's, and that one failed which was refused, or could not begin before its
/// hour was over; the next smaller job of the hour runs in place of one refused.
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

            await RunHourAsync(server, name, Due(server.Schedule, zone, today, local.Hour), hour, cancellationToken);
        }
    }

    /// <summary>The jobs of the server's schedule in the hour, biggest first.</summary>
    private static List<ScheduledJob> Due(ServerSchedule schedule, TimeZoneInfo zone, DateOnly today, int hour)
    {
        bool At(int? scheduled) => scheduled is { } at && zone.RunHourOn(today, at) == hour;

        List<ScheduledJob> due = [];
        if (At(schedule.UpdateHour))
        {
            due.Add(ScheduledJob.Update);
        }

        if (schedule.BackupHours.Any(backup => At(backup)))
        {
            due.Add(ScheduledJob.BackUp);
        }

        if (At(schedule.RestartHour))
        {
            due.Add(ScheduledJob.Restart);
        }

        return due;
    }

    // The first job that begins does the smaller ones' work too; one that waits keeps them waiting.
    private async Task RunHourAsync(ScheduledServer server, string name, List<ScheduledJob> due, DateTime hour, CancellationToken cancellationToken)
    {
        for (var index = 0; index < due.Count; index++)
        {
            var job = new Job(server.Server, due[index], hour);
            if (server.LastRan(job.Kind) == hour)
            {
                continue;
            }

            var outcome = await RunJobAsync(job, name, cancellationToken);
            if (outcome == Outcome.Waiting)
            {
                return;
            }

            if (outcome == Outcome.Begun)
            {
                foreach (var smaller in due.Skip(index + 1).Where(smaller => server.LastRan(smaller) != hour))
                {
                    await schedules.SetRanAsync(server.Server, smaller, hour, cancellationToken);
                }

                return;
            }
        }
    }

    private async Task<Outcome> RunJobAsync(Job job, string name, CancellationToken cancellationToken)
    {
        Result begun;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var schedule = Requester.System(ActorName);
            var services = scope.ServiceProvider;
            begun = job.Kind switch
            {
                ScheduledJob.Update => await services.GetRequiredService<GameUpdates>().UpdateOnScheduleAsync(job.Server, schedule, cancellationToken),
                ScheduledJob.BackUp => await services.GetRequiredService<ServerBackups>().BackUpOnScheduleAsync(job.Server, schedule, cancellationToken),
                _ => await services.GetRequiredService<ServerControl>().RestartOnScheduleAsync(job.Server, schedule, cancellationToken),
            };
        }

        if (begun.Error is { Code: ServerErrors.BusyCode or ServerBackupErrors.NotNowCode or GameUpdateErrors.NotNowCode } wait)
        {
            _waiting[job] = new Waiting(name, wait);
            return Outcome.Waiting;
        }

        // Before it is logged, so a log that fails does not run it again.
        _waiting.Remove(job);
        await schedules.SetRanAsync(job.Server, job.Kind, job.Hour, cancellationToken);
        if (begun.Error is not { } refused)
        {
            return Outcome.Begun;
        }

        await RecordFailedAsync(job, name, refused, cancellationToken);
        return Outcome.Refused;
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
        var action = job.Kind switch
        {
            ScheduledJob.Update => ActivityAction.GameUpdateFailed,
            ScheduledJob.BackUp => ActivityAction.ServerBackupFailed,
            _ => ActivityAction.ServerRestartFailed,
        };
        await activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), action, null, ActorName, server, reason.Details ?? reason.Message),
            cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The server schedules could not do their work; they try again in a minute")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);

    /// <summary>A job of a server's schedule, in the hour on the host's clock it is run in.</summary>
    private sealed record Job(ServerId Server, ScheduledJob Kind, DateTime Hour);

    private sealed record Waiting(string Server, Error Reason);

    private enum Outcome
    {
        Begun,
        Waiting,
        Refused,
    }
}

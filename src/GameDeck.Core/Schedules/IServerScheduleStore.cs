using GameDeck.Core.Servers;

namespace GameDeck.Core.Schedules;

/// <summary>Where each server's schedule is kept, which goes with the server.</summary>
public interface IServerScheduleStore
{
    /// <summary>The server's schedule, <see cref="ServerSchedule.Off"/> if it has none.</summary>
    Task<ServerSchedule> FindAsync(ServerId server, CancellationToken cancellationToken = default);

    /// <summary>Every server that has a schedule, with it.</summary>
    Task<IReadOnlyList<ScheduledServer>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Keeps the schedule in place of the server's last; one that is off is not kept. The
    /// hours its jobs last ran in stay while it is not off.
    /// </summary>
    Task SetAsync(ServerId server, ServerSchedule schedule, CancellationToken cancellationToken = default);

    /// <summary>
    /// Keeps the hour on the host's clock in which the schedule ran the job on the server;
    /// nothing for a server without a schedule.
    /// </summary>
    Task SetRanAsync(ServerId server, ScheduledJob job, DateTime hour, CancellationToken cancellationToken = default);
}

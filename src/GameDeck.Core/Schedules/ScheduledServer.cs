using GameDeck.Core.Servers;

namespace GameDeck.Core.Schedules;

/// <summary>
/// A server's schedule, with the hours on the host's clock in which it last ran each job,
/// so a job runs once in its hour, also when the panel restarts during it.
/// </summary>
/// <param name="Server">The server.</param>
/// <param name="Schedule">Its schedule, which is not off.</param>
/// <param name="LastBackup">The hour in which the schedule last began a backup, or was refused one; null if never.</param>
/// <param name="LastRestart">The same for restarts.</param>
/// <param name="LastUpdate">The same for game updates.</param>
public sealed record ScheduledServer(ServerId Server, ServerSchedule Schedule, DateTime? LastBackup, DateTime? LastRestart, DateTime? LastUpdate)
{
    public DateTime? LastRan(ScheduledJob job) => job switch
    {
        ScheduledJob.BackUp => LastBackup,
        ScheduledJob.Restart => LastRestart,
        _ => LastUpdate,
    };
}

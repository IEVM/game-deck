namespace GameDeck.Core.Updates;

/// <summary>Where the owner's update schedule is kept.</summary>
public interface IUpdateScheduleStore
{
    /// <summary>The schedule, or null if the owner has never set one.</summary>
    Task<UpdateSchedule?> FindAsync(CancellationToken cancellationToken = default);

    Task SetAsync(UpdateSchedule schedule, CancellationToken cancellationToken = default);
}

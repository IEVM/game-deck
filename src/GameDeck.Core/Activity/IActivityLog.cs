namespace GameDeck.Core.Activity;

/// <summary>Where the panel records who did what.</summary>
public interface IActivityLog
{
    Task RecordAsync(ActivityEntry entry, CancellationToken cancellationToken = default);

    /// <summary>The newest entries first.</summary>
    Task<IReadOnlyList<ActivityEntry>> ListRecentAsync(int count, CancellationToken cancellationToken = default);

    /// <summary>The newest entries of these actions first.</summary>
    Task<IReadOnlyList<ActivityEntry>> ListRecentAsync(
        int count,
        IReadOnlyCollection<ActivityAction> actions,
        CancellationToken cancellationToken = default);
}

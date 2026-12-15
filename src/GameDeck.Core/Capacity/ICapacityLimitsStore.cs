namespace GameDeck.Core.Capacity;

/// <summary>Where the panel keeps the owner's <see cref="CapacityLimits"/>.</summary>
public interface ICapacityLimitsStore
{
    /// <summary>The limits, or null if the owner has never set them.</summary>
    Task<CapacityLimits?> FindAsync(CancellationToken cancellationToken = default);

    Task SetAsync(CapacityLimits limits, CancellationToken cancellationToken = default);
}

using GameDeck.Core;

namespace GameDeck.Persistence.Capacity;

/// <summary>The one row that holds the owner's capacity limits.</summary>
internal sealed class StoredCapacityLimits(MemorySize baseline, MemorySize reserve)
{
    public const int OnlyId = 1;

    public int Id { get; private set; } = OnlyId;

    public MemorySize Baseline { get; set; } = baseline;

    public MemorySize Reserve { get; set; } = reserve;
}

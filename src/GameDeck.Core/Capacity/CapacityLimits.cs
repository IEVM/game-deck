namespace GameDeck.Core.Capacity;

/// <summary>The RAM the owner keeps back from game servers.</summary>
/// <param name="Baseline">What the host and everything else on it use: the system, the panel, other services.</param>
/// <param name="Reserve">A safety margin on top, for servers that use more than planned.</param>
public sealed record CapacityLimits(MemorySize Baseline, MemorySize Reserve)
{
    /// <summary>The most either may be.</summary>
    public static readonly MemorySize Most = MemorySize.FromGibibytes(1024);

    /// <summary>Until the owner sets them.</summary>
    public static CapacityLimits Default { get; } = new(MemorySize.FromGibibytes(4), MemorySize.FromGibibytes(2));

    /// <summary>The limits in words, as the activity log shows them.</summary>
    public override string ToString() => $"baseline {Baseline}, reserve {Reserve}";
}

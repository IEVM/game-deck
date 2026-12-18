namespace GameDeck.Core.Capacity;

/// <summary>The RAM the owner keeps back from game servers.</summary>
/// <param name="Mode">Whether the baseline is measured or the owner's <paramref name="Baseline"/>.</param>
/// <param name="Baseline">
/// What the host and everything else on it use, as the owner puts it: the system, the panel,
/// other services. While the baseline is measured, it counts until there is a measurement.
/// </param>
/// <param name="Reserve">A safety margin on top, for servers that use more than planned.</param>
public sealed record CapacityLimits(BaselineMode Mode, MemorySize Baseline, MemorySize Reserve)
{
    /// <summary>The most either may be.</summary>
    public static readonly MemorySize Most = MemorySize.FromGibibytes(1024);

    /// <summary>Until the owner sets them.</summary>
    public static CapacityLimits Default { get; } = new(BaselineMode.Measured, MemorySize.FromGibibytes(4), MemorySize.FromGibibytes(2));

    /// <summary>The limits in words, as the activity log shows them.</summary>
    public override string ToString() => Mode switch
    {
        BaselineMode.Measured => $"baseline measured, {Baseline} until it is, reserve {Reserve}",
        _ => $"baseline {Baseline}, reserve {Reserve}",
    };
}

/// <summary>Where the baseline of the RAM plan comes from.</summary>
public enum BaselineMode
{
    /// <summary>From the usage history, by <see cref="BaselineMeasurement"/>.</summary>
    Measured,

    /// <summary>The owner's amount.</summary>
    Set,
}

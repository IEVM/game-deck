using GameDeck.Core.Servers;
using GameDeck.Core.Usage;

namespace GameDeck.Persistence.Usage;

/// <summary>One row of the usage history: a <see cref="UsageMinute"/>, its figures flattened into columns.</summary>
internal sealed class StoredUsageMinute
{
    public long Id { get; private set; }

    public DateTimeOffset Minute { get; private set; }

    /// <summary>Null for the whole host.</summary>
    public ServerId? ServerId { get; private set; }

    public double MemoryAverage { get; private set; }

    public double MemoryPeak { get; private set; }

    public double MemorySeconds { get; private set; }

    public double? CpuAverage { get; private set; }

    public double? CpuPeak { get; private set; }

    public double? CpuSeconds { get; private set; }

    public double? RestAverage { get; private set; }

    public double? RestPeak { get; private set; }

    public double? RestSeconds { get; private set; }

    public static StoredUsageMinute From(UsageMinute minute) => new()
    {
        Minute = minute.Minute,
        ServerId = minute.Server,
        MemoryAverage = minute.Memory.Average,
        MemoryPeak = minute.Memory.Peak,
        MemorySeconds = minute.Memory.Covered.TotalSeconds,
        CpuAverage = minute.Cpu?.Average,
        CpuPeak = minute.Cpu?.Peak,
        CpuSeconds = minute.Cpu?.Covered.TotalSeconds,
        RestAverage = minute.Rest?.Average,
        RestPeak = minute.Rest?.Peak,
        RestSeconds = minute.Rest?.Covered.TotalSeconds,
    };

    public UsageMinute ToMinute() => new(
        Minute,
        ServerId,
        new UsageFigure(MemoryAverage, MemoryPeak, TimeSpan.FromSeconds(MemorySeconds)),
        Figure(CpuAverage, CpuPeak, CpuSeconds),
        Figure(RestAverage, RestPeak, RestSeconds));

    private static UsageFigure? Figure(double? average, double? peak, double? seconds) =>
        average is { } knownAverage && peak is { } knownPeak && seconds is { } knownSeconds
            ? new UsageFigure(knownAverage, knownPeak, TimeSpan.FromSeconds(knownSeconds))
            : null;
}

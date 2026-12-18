using GameDeck.Core.Servers;
using GameDeck.Core.Usage;

namespace GameDeck.Ui.Usage;

/// <summary>Which of a stretch's figures a history chart draws.</summary>
public enum UsageMeasure
{
    /// <summary>The average, weighted by time.</summary>
    Average,

    /// <summary>The highest reading.</summary>
    Peak,
}

/// <summary>What the host or a server used at one point of a chart.</summary>
/// <param name="Memory">The RAM in use, in bytes.</param>
/// <param name="Cpu">The share of the host's CPU, in percent; null if it was not measured.</param>
public readonly record struct UsageAmounts(double Memory, double? Cpu);

/// <summary>
/// One point of the usage charts: a live sample, or a step of the history with the figure
/// chosen to draw.
/// </summary>
/// <param name="At">When, in UTC.</param>
/// <param name="Host">The whole host; null if it was not measured.</param>
/// <param name="Servers">The servers that ran, by ID.</param>
public sealed record UsageMoment(DateTimeOffset At, UsageAmounts? Host, IReadOnlyDictionary<ServerId, UsageAmounts> Servers)
{
    public static UsageMoment Of(UsageSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        return new(
            sample.At,
            sample.Host is { } host ? new UsageAmounts(host.MemoryUsed.Bytes, host.CpuPercent) : null,
            sample.Servers.ToDictionary(server => server.Key, server => new UsageAmounts(server.Value.Memory.Bytes, server.Value.CpuPercent)));
    }

    public static UsageMoment Of(UsageStep step, UsageMeasure measure)
    {
        ArgumentNullException.ThrowIfNull(step);

        double Pick(UsageFigure figure) => measure == UsageMeasure.Peak ? figure.Peak : figure.Average;
        UsageAmounts Amounts(UsageSummary summary) => new(Pick(summary.Memory), summary.Cpu is { } cpu ? Pick(cpu) : null);

        return new(
            step.At,
            step.Host is { } host ? Amounts(host) : null,
            step.Servers.ToDictionary(server => server.Key, server => Amounts(server.Value)));
    }
}

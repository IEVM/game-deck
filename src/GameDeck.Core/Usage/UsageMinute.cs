using GameDeck.Core.Servers;

namespace GameDeck.Core.Usage;

/// <summary>What the host or one server used during one minute, as the history keeps it.</summary>
/// <param name="Minute">The minute's start, in UTC.</param>
/// <param name="Server">The server; null for the whole host.</param>
/// <param name="Memory">The RAM in use, in bytes.</param>
/// <param name="Cpu">The share of the host's CPU, in percent; null if no reading in the minute had it.</param>
/// <param name="Rest">
/// For the whole host, the RAM in use besides the servers, in bytes: the system, the panel
/// and other services. Null for a server, and when Docker did not answer in the minute.
/// </param>
public sealed record UsageMinute(DateTimeOffset Minute, ServerId? Server, UsageFigure Memory, UsageFigure? Cpu, UsageFigure? Rest = null);

/// <summary>
/// What one figure, such as the RAM a server used, came to over a stretch of time: the
/// average of its readings, each weighted by the time it covers, so a minute read every 2
/// seconds for a while counts no more than one read every 10; and the highest reading.
/// </summary>
/// <param name="Average">The readings' average, weighted by the time each covers.</param>
/// <param name="Peak">The highest reading.</param>
/// <param name="Covered">The time the readings cover together.</param>
public readonly record struct UsageFigure(double Average, double Peak, TimeSpan Covered)
{
    /// <summary>
    /// The figures of a longer stretch made of shorter ones, weighted by the time each
    /// covers in turn; null if none covers any time.
    /// </summary>
    public static UsageFigure? Combine(IEnumerable<UsageFigure> figures)
    {
        ArgumentNullException.ThrowIfNull(figures);

        double weighted = 0;
        var peak = double.MinValue;
        var covered = TimeSpan.Zero;
        foreach (var figure in figures.Where(figure => figure.Covered > TimeSpan.Zero))
        {
            weighted += figure.Average * figure.Covered.TotalSeconds;
            peak = Math.Max(peak, figure.Peak);
            covered += figure.Covered;
        }

        return covered == TimeSpan.Zero ? null : new UsageFigure(weighted / covered.TotalSeconds, peak, covered);
    }
}

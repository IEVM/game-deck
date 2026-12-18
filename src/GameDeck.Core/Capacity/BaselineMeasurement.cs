using GameDeck.Core.Usage;

namespace GameDeck.Core.Capacity;

/// <summary>
/// Measures the baseline of the RAM plan: what the host used besides the servers in 99 of
/// 100 minutes of the last 7 days, so a backup every night counts, but not one odd minute.
/// The reserve covers the minutes above it. There is no measurement until the history has
/// an hour of such minutes. A measurement holds until the minute ends, as minutes are only
/// kept once they have ended.
/// </summary>
public sealed class BaselineMeasurement(IUsageHistory history, TimeProvider time)
{
    /// <summary>How far back the minutes count.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(7);

    /// <summary>Of each 100 minutes, how many the baseline covers.</summary>
    public const int Percentile = 99;

    /// <summary>The fewest minutes it is measured from.</summary>
    public const int LeastMinutes = 60;

    private Measured? _last;

    /// <summary>The baseline as measured; null until the history has enough minutes.</summary>
    public async Task<MemorySize?> ReadAsync(CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var minute = new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerMinute), TimeSpan.Zero);
        if (_last is { } last && last.Minute == minute)
        {
            return last.Baseline;
        }

        var rest = (await history.ListHostAsync(minute - Window, cancellationToken))
            .Select(each => each.Rest)
            .OfType<UsageFigure>()
            .Select(figure => figure.Average)
            .Order()
            .ToList();

        // The nearest rank: the least that the percentile of the minutes are not above.
        MemorySize? baseline = rest.Count < LeastMinutes
            ? null
            : new MemorySize((long)Math.Ceiling(rest[(((rest.Count * Percentile) + 99) / 100) - 1]));
        _last = new Measured(minute, baseline);
        return baseline;
    }

    private sealed record Measured(DateTimeOffset Minute, MemorySize? Baseline);
}

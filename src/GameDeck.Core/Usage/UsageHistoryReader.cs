namespace GameDeck.Core.Usage;

/// <summary>
/// Reads the usage history for charts: every step of a range, up to the step with the last
/// minute that can have been kept, each combining its minutes by the time they cover. A
/// step without minutes, such as while the panel was stopped, is empty, so a chart leaves
/// a gap there.
/// </summary>
public sealed class UsageHistoryReader(IUsageHistory history, TimeProvider time)
{
    public async Task<IReadOnlyList<UsageStep>> ReadAsync(UsageRange range, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(range);

        // The minute under way is not kept until it has ended.
        var last = StartOfStep(time.GetUtcNow() - TimeSpan.FromMinutes(1), range.Step);
        var first = last - (range.Step * (range.Steps - 1));
        var end = last + range.Step;

        var steps = (await history.ListAsync(first, cancellationToken))
            .Where(minute => minute.Minute < end)
            .ToLookup(minute => StartOfStep(minute.Minute, range.Step));

        return [.. Enumerable.Range(0, range.Steps).Select(index =>
        {
            var at = first + (range.Step * index);
            var minutes = steps[at].ToList();
            var servers = minutes.Where(minute => minute.Server is not null)
                .GroupBy(minute => minute.Server!.Value)
                .ToDictionary(server => server.Key, server => Summary(server)!);
            return new UsageStep(at, Summary(minutes.Where(minute => minute.Server is null)), servers);
        })];
    }

    private static UsageSummary? Summary(IEnumerable<UsageMinute> minutes)
    {
        var list = minutes.ToList();
        return UsageFigure.Combine(list.Select(minute => minute.Memory)) is { } memory
            ? new UsageSummary(memory, UsageFigure.Combine(list.Select(minute => minute.Cpu).OfType<UsageFigure>()))
            : null;
    }

    private static DateTimeOffset StartOfStep(DateTimeOffset at, TimeSpan step)
    {
        var utc = at.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % step.Ticks), TimeSpan.Zero);
    }
}

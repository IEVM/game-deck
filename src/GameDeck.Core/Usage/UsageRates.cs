using GameDeck.Core.Containers;

namespace GameDeck.Core.Usage;

/// <summary>
/// Turns two readings into what was used between them. Without a reading before, or when
/// a counter went back, as after a restart, a rate is null rather than a guess.
/// </summary>
public static class UsageRates
{
    public static HostSample Host(HostUsage? before, HostUsage now)
    {
        ArgumentNullException.ThrowIfNull(now);

        double? cpu = before is not null && now.CpuTime > before.CpuTime && now.CpuBusy >= before.CpuBusy
            ? Percent((now.CpuBusy - before.CpuBusy) / (now.CpuTime - before.CpuTime))
            : null;
        var elapsed = before is null ? TimeSpan.Zero : now.ReadAt - before.ReadAt;

        return new HostSample(
            now.Memory,
            now.MemoryUsed,
            now.SwapUsed,
            now.Cores,
            cpu,
            ShareOf(elapsed, before?.CpuWait, now.CpuWait),
            ShareOf(elapsed, before?.MemoryWait, now.MemoryWait),
            now.Load);
    }

    /// <param name="before">The server's reading before, if it was running then.</param>
    /// <param name="now">The server's reading now.</param>
    /// <param name="hostCores">The host's cores, for the server's share of them; null if unknown.</param>
    public static ServerSample Server(ContainerUsage? before, ContainerUsage now, int? hostCores)
    {
        ArgumentNullException.ThrowIfNull(now);

        var elapsed = before is null ? TimeSpan.Zero : now.ReadAt - before.ReadAt;
        double? cpu = before is not null && hostCores > 0 && elapsed > TimeSpan.Zero && now.CpuTime >= before.CpuTime
            ? Percent((now.CpuTime - before.CpuTime) / (elapsed * hostCores.Value))
            : null;

        // Docker counts periods only under a CPU limit; one that ran in none since the
        // reading before was idle, so the limit held it back in none.
        double? throttled =
            now.CpuPeriods == 0 || before is null || now.CpuPeriods < before.CpuPeriods || now.ThrottledPeriods < before.ThrottledPeriods ? null
            : now.CpuPeriods == before.CpuPeriods ? 0
            : Percent((double)(now.ThrottledPeriods - before.ThrottledPeriods) / (now.CpuPeriods - before.CpuPeriods));

        return new ServerSample(now.Memory, cpu, throttled);
    }

    /// <summary>The share of the time that a counter of time grew by.</summary>
    private static double? ShareOf(TimeSpan elapsed, TimeSpan? before, TimeSpan? now) =>
        elapsed > TimeSpan.Zero && before is { } start && now is { } end && end >= start
            ? Percent((end - start) / elapsed)
            : null;

    private static double Percent(double fraction) => Math.Clamp(fraction * 100, 0, 100);
}

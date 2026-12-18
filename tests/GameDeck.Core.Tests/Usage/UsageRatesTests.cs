using GameDeck.Core.Containers;
using GameDeck.Core.Usage;

namespace GameDeck.Core.Tests.Usage;

public sealed class UsageRatesTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);

    private static readonly HostUsage _host = new(
        _at,
        Memory: MemorySize.FromGibibytes(32),
        MemoryUsed: MemorySize.FromGibibytes(20),
        SwapUsed: MemorySize.FromMebibytes(256),
        Cores: 8,
        CpuTime: TimeSpan.FromHours(100),
        CpuBusy: TimeSpan.FromHours(10),
        CpuWait: TimeSpan.FromMinutes(5),
        MemoryWait: TimeSpan.FromSeconds(30),
        Load: 2.5);

    [Fact]
    public void The_host_is_taken_as_it_is_now_with_its_rates_since_the_reading_before()
    {
        // 10 seconds on 8 cores: 80 seconds of CPU time, of which 20 busy.
        var now = _host with
        {
            ReadAt = _at.AddSeconds(10),
            MemoryUsed = MemorySize.FromGibibytes(21),
            CpuTime = _host.CpuTime + TimeSpan.FromSeconds(80),
            CpuBusy = _host.CpuBusy + TimeSpan.FromSeconds(20),
            CpuWait = _host.CpuWait + TimeSpan.FromSeconds(1),
            MemoryWait = _host.MemoryWait + TimeSpan.FromSeconds(5),
            Load = 3,
        };

        UsageRates.Host(_host, now).ShouldBe(new HostSample(
            MemorySize.FromGibibytes(32),
            MemorySize.FromGibibytes(21),
            MemorySize.FromMebibytes(256),
            Cores: 8,
            CpuPercent: 25,
            CpuWaitPercent: 10,
            MemoryWaitPercent: 50,
            Load: 3));
    }

    [Fact]
    public void The_first_reading_of_the_host_has_no_rates()
    {
        var sample = UsageRates.Host(null, _host);

        sample.MemoryUsed.ShouldBe(MemorySize.FromGibibytes(20));
        sample.CpuPercent.ShouldBeNull();
        sample.CpuWaitPercent.ShouldBeNull();
        sample.MemoryWaitPercent.ShouldBeNull();
    }

    [Fact]
    public void The_hosts_waits_are_unknown_where_the_kernel_does_not_count_them()
    {
        var before = _host with { CpuWait = null, MemoryWait = null };
        var now = before with { ReadAt = _at.AddSeconds(10), CpuTime = _host.CpuTime + TimeSpan.FromSeconds(80) };

        var sample = UsageRates.Host(before, now);

        sample.CpuPercent.ShouldBe(0);
        sample.CpuWaitPercent.ShouldBeNull();
        sample.MemoryWaitPercent.ShouldBeNull();
    }

    [Fact]
    public void Counters_that_went_back_give_no_rates()
    {
        // As after the host restarted between the readings.
        var now = _host with
        {
            ReadAt = _at.AddSeconds(10),
            CpuTime = TimeSpan.FromSeconds(80),
            CpuBusy = TimeSpan.FromSeconds(20),
            CpuWait = TimeSpan.Zero,
            MemoryWait = TimeSpan.Zero,
        };

        var sample = UsageRates.Host(_host, now);

        sample.CpuPercent.ShouldBeNull();
        sample.CpuWaitPercent.ShouldBeNull();
        sample.MemoryWaitPercent.ShouldBeNull();
    }

    [Fact]
    public void A_servers_CPU_is_its_share_of_all_the_hosts_cores()
    {
        var before = new ContainerUsage(_at, MemorySize.FromGibibytes(6), TimeSpan.FromHours(1));

        // 2 of 8 cores busy for 10 seconds.
        var now = new ContainerUsage(_at.AddSeconds(10), MemorySize.FromGibibytes(7), TimeSpan.FromHours(1) + TimeSpan.FromSeconds(20));

        UsageRates.Server(before, now, hostCores: 8).ShouldBe(new ServerSample(MemorySize.FromGibibytes(7), CpuPercent: 25, ThrottledPercent: null));
    }

    [Fact]
    public void A_servers_CPU_is_unknown_without_a_reading_before_or_the_hosts_cores_or_after_a_restart()
    {
        var before = new ContainerUsage(_at, MemorySize.FromGibibytes(6), TimeSpan.FromHours(1));
        var now = new ContainerUsage(_at.AddSeconds(10), MemorySize.FromGibibytes(6), TimeSpan.FromSeconds(3));

        UsageRates.Server(null, now, hostCores: 8).CpuPercent.ShouldBeNull();
        UsageRates.Server(before, before with { ReadAt = now.ReadAt }, hostCores: null).CpuPercent.ShouldBeNull();
        UsageRates.Server(before, now, hostCores: 8).CpuPercent.ShouldBeNull();
    }

    [Theory]
    [InlineData(100, 25, 200, 75, 50.0)]
    [InlineData(100, 25, 100, 25, 0.0)]
    [InlineData(100, 25, 300, 225, 100.0)]
    public void A_server_under_a_CPU_limit_is_throttled_in_the_share_of_periods_it_was_held_back_in(
        long periodsBefore, long throttledBefore, long periodsNow, long throttledNow, double expected)
    {
        var before = new ContainerUsage(_at, MemorySize.FromGibibytes(6), TimeSpan.FromHours(1), periodsBefore, throttledBefore);
        var now = before with { ReadAt = _at.AddSeconds(10), CpuPeriods = periodsNow, ThrottledPeriods = throttledNow };

        UsageRates.Server(before, now, hostCores: 8).ThrottledPercent.ShouldBe(expected);
    }

    [Fact]
    public void Throttling_is_unknown_without_a_limit_a_reading_before_or_after_a_restart()
    {
        var unlimited = new ContainerUsage(_at, MemorySize.FromGibibytes(6), TimeSpan.FromHours(1));
        var limited = unlimited with { CpuPeriods = 100, ThrottledPeriods = 25 };
        var restarted = limited with { ReadAt = _at.AddSeconds(10), CpuPeriods = 10, ThrottledPeriods = 0 };

        UsageRates.Server(unlimited, unlimited with { ReadAt = _at.AddSeconds(10) }, hostCores: 8).ThrottledPercent.ShouldBeNull();
        UsageRates.Server(null, limited, hostCores: 8).ThrottledPercent.ShouldBeNull();
        UsageRates.Server(limited, restarted, hostCores: 8).ThrottledPercent.ShouldBeNull();
    }
}

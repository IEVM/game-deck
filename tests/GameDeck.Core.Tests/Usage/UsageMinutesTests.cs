using GameDeck.Core.Servers;
using GameDeck.Core.Usage;

namespace GameDeck.Core.Tests.Usage;

public sealed class UsageMinutesTests
{
    private static readonly DateTimeOffset _minute = new(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);
    private static readonly ServerId _minecraft = new(Guid.NewGuid());
    private static readonly ServerId _valheim = new(Guid.NewGuid());

    private readonly UsageMinutes _minutes = new();

    [Fact]
    public void A_minute_ends_with_the_first_sample_of_the_next()
    {
        _minutes.Add(Sample(0, hostMemory: 8, hostCpu: 10)).ShouldBeEmpty();
        _minutes.Add(Sample(50, hostMemory: 8, hostCpu: 10)).ShouldBeEmpty();

        var ended = _minutes.Add(Sample(60, hostMemory: 8, hostCpu: 10));

        var host = ended.ShouldHaveSingleItem();
        host.Minute.ShouldBe(_minute);
        host.Server.ShouldBeNull();
    }

    [Fact]
    public void Readings_are_weighted_by_the_time_they_cover()
    {
        // Every 10 seconds, then every 2 while someone watched: the 2-second readings count
        // for 2 seconds each, not as much as a 10-second one.
        _minutes.Add(Sample(0, hostMemory: 4, hostCpu: 10));
        _minutes.Add(Sample(10, hostMemory: 4, hostCpu: 10));
        _minutes.Add(Sample(20, hostMemory: 4, hostCpu: 10));
        for (var second = 22; second <= 30; second += 2)
        {
            _minutes.Add(Sample(second, hostMemory: 16, hostCpu: 90));
        }

        var host = _minutes.Add(Sample(60, hostMemory: 4, hostCpu: 10)).ShouldHaveSingleItem();

        // 30 seconds at 4 GiB and 10 %, 10 at 16 GiB and 90 %.
        host.Memory.Covered.ShouldBe(TimeSpan.FromSeconds(40));
        host.Memory.Average.ShouldBe(Gib(7), tolerance: 1);
        host.Memory.Peak.ShouldBe(Gib(16));
        host.Cpu.ShouldNotBeNull().Average.ShouldBe(30, tolerance: 1e-9);
        host.Cpu.Value.Peak.ShouldBe(90);
    }

    [Fact]
    public void A_reading_covers_at_most_the_longest_interval()
    {
        // The first reading, and one after the panel was paused, count as one interval.
        _minutes.Add(Sample(0, hostMemory: 4, hostCpu: null));
        _minutes.Add(Sample(55, hostMemory: 8, hostCpu: 20));

        var host = _minutes.Add(Sample(60, hostMemory: 8, hostCpu: 20)).ShouldHaveSingleItem();

        host.Memory.Covered.ShouldBe(2 * UsageSampler.Interval);
        host.Memory.Average.ShouldBe(Gib(6), tolerance: 1);
        host.Cpu.ShouldNotBeNull().Covered.ShouldBe(UsageSampler.Interval);
    }

    [Fact]
    public void Each_server_that_ran_gets_its_own_minute()
    {
        _minutes.Add(Sample(0, hostMemory: 8, hostCpu: 30, (_minecraft, Used(6, null))));
        _minutes.Add(Sample(10, hostMemory: 8, hostCpu: 30, (_minecraft, Used(6, 25)), (_valheim, Used(2, null))));

        var ended = _minutes.Add(Sample(60, hostMemory: 8, hostCpu: 30));

        ended.Select(minute => minute.Server).ShouldBe([null, _minecraft, _valheim], ignoreOrder: true);
        var minecraft = ended.Single(minute => minute.Server == _minecraft);
        minecraft.Memory.Covered.ShouldBe(2 * UsageSampler.Interval);
        minecraft.Cpu.ShouldNotBeNull().Average.ShouldBe(25);

        // Started in the last reading, so no CPU rate yet.
        ended.Single(minute => minute.Server == _valheim).Cpu.ShouldBeNull();
    }

    [Fact]
    public void The_hosts_minute_has_what_it_used_besides_the_servers_while_Docker_answered()
    {
        _minutes.Add(Sample(0, hostMemory: 9, hostCpu: 30, (_minecraft, Used(6, 25)), (_valheim, Used(2, 5))));
        _minutes.Add(Sample(10, hostMemory: 9, hostCpu: 30, (_minecraft, Used(6, 25))));

        // Without Docker its servers cannot be told from the rest, so the reading counts for the host only.
        _minutes.Add(Sample(20, hostMemory: 9, hostCpu: 30) with { ServersRead = false });

        var host = _minutes.Add(Sample(60, hostMemory: 8, hostCpu: 30)).Single(minute => minute.Server is null);

        // 10 seconds at 1 GiB and 10 at 3 GiB besides the servers.
        host.Memory.Covered.ShouldBe(TimeSpan.FromSeconds(30));
        var rest = host.Rest.ShouldNotBeNull();
        rest.Covered.ShouldBe(TimeSpan.FromSeconds(20));
        rest.Average.ShouldBe(Gib(2), tolerance: 1);
        rest.Peak.ShouldBe(Gib(3));
    }

    [Fact]
    public void Besides_the_servers_the_host_uses_no_less_than_nothing()
    {
        // Docker counts some of a server's cache that the host counts as free.
        _minutes.Add(Sample(0, hostMemory: 6, hostCpu: 30, (_minecraft, Used(7, 25))));

        var host = _minutes.Add(Sample(60, hostMemory: 6, hostCpu: 30)).Single(minute => minute.Server is null);

        host.Rest.ShouldNotBeNull().Average.ShouldBe(0);
    }

    [Fact]
    public void Without_Docker_the_hosts_minute_has_nothing_besides_the_servers()
    {
        _minutes.Add(Sample(0, hostMemory: 8, hostCpu: 30) with { ServersRead = false });

        var host = _minutes.Add(Sample(60, hostMemory: 8, hostCpu: 30)).ShouldHaveSingleItem();

        host.Rest.ShouldBeNull();
    }

    [Fact]
    public void A_minute_without_readings_is_not_kept()
    {
        _minutes.Add(Sample(0, hostMemory: null, hostCpu: null));

        var ended = _minutes.Add(Sample(60, hostMemory: 8, hostCpu: 30));

        ended.ShouldBeEmpty();
    }

    [Fact]
    public void Minutes_start_on_the_minute_in_utc()
    {
        var zurich = new DateTimeOffset(2026, 12, 18, 21, 0, 30, TimeSpan.FromHours(1));
        _minutes.Add(Sample(0, hostMemory: 8, hostCpu: 30) with { At = zurich });

        var ended = _minutes.Add(Sample(0, hostMemory: 8, hostCpu: 30) with { At = zurich.AddMinutes(1) });

        ended.ShouldHaveSingleItem().Minute.ShouldBe(_minute);
        ended[0].Minute.Offset.ShouldBe(TimeSpan.Zero);
    }

    private static UsageSample Sample(int second, decimal? hostMemory, double? hostCpu, params (ServerId Server, ServerSample Used)[] servers) => new(
        _minute.AddSeconds(second),
        hostMemory is { } memory
            ? new HostSample(MemorySize.FromGibibytes(32), MemorySize.FromGibibytes(memory), MemorySize.Zero, Cores: 8, hostCpu, 0, 0, Load: 1)
            : null,
        ServersRead: true,
        servers.ToDictionary(each => each.Server, each => each.Used));

    private static ServerSample Used(decimal gibibytes, double? cpu) => new(MemorySize.FromGibibytes(gibibytes), cpu, null);

    private static double Gib(decimal gibibytes) => MemorySize.FromGibibytes(gibibytes).Bytes;
}

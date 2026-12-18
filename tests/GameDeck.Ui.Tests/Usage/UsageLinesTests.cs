using GameDeck.Core;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using GameDeck.Ui.Usage;

namespace GameDeck.Ui.Tests.Usage;

public sealed class UsageLinesTests
{
    private static readonly DateTimeOffset _start = new(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);

    private static readonly HostSample _host = new(
        Memory: MemorySize.FromGibibytes(32),
        MemoryUsed: MemorySize.FromGibibytes(12),
        SwapUsed: MemorySize.Zero,
        Cores: 8,
        CpuPercent: 40,
        CpuWaitPercent: 0,
        MemoryWaitPercent: 0,
        Load: 3);

    private static readonly ServerSummary _minecraft = Server("Minecraft");
    private static readonly ServerSummary _valheim = Server("Valheim");
    private static readonly ServerSummary _terraria = Server("Terraria");

    [Fact]
    public void The_host_comes_first_then_each_server_that_ran_in_the_order_listed()
    {
        var lines = UsageLines.From(
            [Sample(0, (_valheim, Used(3, 10))), Sample(1, (_minecraft, Used(6, 25)))],
            [_minecraft, _terraria, _valheim],
            TimeZoneInfo.Utc);

        lines.Memory.Select(line => (line.Name, line.Colour)).ShouldBe(
        [
            (UsageLines.HostName, GameDeckTheme.ChartWholeColour),
            ("Minecraft", GameDeckTheme.ChartColours[0]),
            ("Valheim", GameDeckTheme.ChartColours[1]),
        ]);
        lines.Cpu.Select(line => line.Name).ShouldBe(lines.Memory.Select(line => line.Name));
        lines.HostMemory.ShouldBe(32);
    }

    [Fact]
    public void Each_line_has_a_point_for_every_sample_with_a_gap_where_nothing_was_measured()
    {
        var lines = UsageLines.From(
            [
                Sample(0, (_minecraft, Used(6, null))),
                Sample(1, (_minecraft, Used(6.5m, 25))) with { Host = null },
                Sample(2),
                Sample(3, (_minecraft, Used(7, 30))) with { ServersRead = false, Servers = new Dictionary<ServerId, ServerSample>() },
            ],
            [_minecraft],
            TimeZoneInfo.Utc);

        Values(lines.Memory[0]).ShouldBe([12, null, 12, 12]);
        Values(lines.Cpu[0]).ShouldBe([40, null, 40, 40]);
        Values(lines.Memory[1]).ShouldBe([6, 6.5, null, null]);
        Values(lines.Cpu[1]).ShouldBe([null, 25, null, null]);
    }

    [Fact]
    public void Points_are_placed_on_the_hosts_clock()
    {
        var zurich = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");

        var lines = UsageLines.From([Sample(0), Sample(1)], [], zurich);

        lines.Memory[0].Points.Select(point => point.At).ShouldBe(
            [new DateTime(2026, 12, 18, 21, 0, 0), new DateTime(2026, 12, 18, 21, 0, 10)]);
    }

    [Fact]
    public void The_host_size_is_its_latest_reading_and_unknown_without_one()
    {
        UsageLines.From([Sample(0), Sample(1) with { Host = null }], [], TimeZoneInfo.Utc).HostMemory.ShouldBe(32);
        UsageLines.From([Sample(0) with { Host = null }], [], TimeZoneInfo.Utc).HostMemory.ShouldBeNull();
    }

    [Fact]
    public void Servers_past_the_last_colour_are_added_up_into_one_line()
    {
        var servers = Enumerable.Range(1, GameDeckTheme.ChartColours.Count + 2).Select(number => Server($"Server {number}")).ToList();
        var running = servers.Select(server => (server, Used(1, 5))).ToArray();
        var named = GameDeckTheme.ChartColours.Count - 1;

        var lines = UsageLines.From(
            [
                Sample(0, running),
                Sample(1, [.. running[..^1], (servers[^1], Used(1, null))]),
                Sample(2, running[..named]),
            ],
            servers,
            TimeZoneInfo.Utc);

        lines.Memory.Select(line => line.Colour).ShouldBe(
            [GameDeckTheme.ChartWholeColour, .. GameDeckTheme.ChartColours.Take(named), GameDeckTheme.ChartRestColour]);
        lines.Memory[^1].Name.ShouldBe(UsageLines.OthersName);
        lines.Memory[^2].Name.ShouldBe($"Server {named}");

        // Three servers in the rest; while one's CPU is not known yet, neither is their sum.
        Values(lines.Memory[^1]).ShouldBe([3, 3, null]);
        Values(lines.Cpu[^1]).ShouldBe([15, null, null]);
    }

    private static UsageSample Sample(int index, params (ServerSummary Server, ServerSample Used)[] running) => new(
        _start.AddSeconds(10 * index),
        _host,
        ServersRead: true,
        running.ToDictionary(each => each.Server.Id, each => each.Used));

    private static ServerSample Used(decimal gibibytes, double? cpu) => new(MemorySize.FromGibibytes(gibibytes), cpu, null);

    private static ServerSummary Server(string name) =>
        new(new ServerId(Guid.NewGuid()), name, name.ToLowerInvariant(), _start);

    private static double?[] Values(UsageLine line) => [.. line.Points.Select(point => point.Value)];
}

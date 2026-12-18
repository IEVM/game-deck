using Bunit;
using GameDeck.Core;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using GameDeck.Ui.Components.Usage;
using GameDeck.Ui.Tests.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Usage;

/// <summary>The usage charts, on the panel's own services, with its history.</summary>
public sealed class UsageChartsCardTests : PageTests
{
    private static readonly ServerSummary _minecraft = new(new ServerId(Guid.NewGuid()), "Minecraft", "minecraft", DateTimeOffset.UnixEpoch);

    private IUsageHistory History => Panel.Provider.GetRequiredService<IUsageHistory>();

    private DateTimeOffset Now => Panel.Time.GetUtcNow();

    [Fact]
    public void Waits_for_a_second_sample_before_drawing()
    {
        var card = Show(Sample(0));

        card.Find("[data-usage-charts]").TextContent.ShouldContain("The charts fill in as the panel measures.");
        card.FindAll("[data-chart]").ShouldBeEmpty();
    }

    [Fact]
    public void Charts_the_ram_and_cpu_of_the_host_and_each_server()
    {
        var card = Show(Sample(0), Sample(1));

        card.Find("[data-usage-charts] h2").TextContent.ShouldBe("Usage over time");
        card.FindAll("[data-legend] [data-line]").Select(line => line.TextContent).ShouldBe(["Whole host", "Minecraft"]);

        var charts = card.FindComponents<MudChart<double>>();
        charts.Count.ShouldBe(2);
        var (memory, cpu) = (charts[0].Instance, charts[1].Instance);
        memory.ChartSeries.Select(series => series.Name).ShouldBe(["Whole host", "Minecraft"]);
        memory.ChartSeries[1].Data.Points.Select(point => point.Y).ShouldBe([5, 6]);
        cpu.ChartSeries[1].Data.Points.Select(point => point.Y).ShouldBe([20, 20]);

        // Each axis ends at all there is, in four steps.
        var (memoryAxis, cpuAxis) = (memory.ChartOptions.ShouldBeOfType<TimeSeriesChartOptions>(), cpu.ChartOptions.ShouldBeOfType<TimeSeriesChartOptions>());
        (memoryAxis.YAxisSuggestedMax, memoryAxis.YAxisTicks).ShouldBe((16, 4));
        (cpuAxis.YAxisSuggestedMax, cpuAxis.YAxisTicks).ShouldBe((100, 25));
    }

    [Fact]
    public void Leaves_a_gap_where_nothing_was_measured()
    {
        var card = Show(Sample(0), Sample(1), Sample(2), Sample(3) with { Servers = new Dictionary<ServerId, ServerSample>() });

        var memory = card.FindComponents<MudChart<double>>()[0].Instance;
        memory.ChartSeries[1].Data.Points.Select(point => point.HasValue).ShouldBe([true, true, true, false]);
    }

    [Fact]
    public void Draws_each_piece_of_the_hosts_area_on_its_own()
    {
        // MudBlazor closes only the last piece of an area with gaps, and fills the rest wrongly.
        var card = Show(Sample(0), Sample(1), Sample(2) with { Host = null }, Sample(3), Sample(4) with { Host = null });

        var memory = card.FindComponents<MudChart<double>>()[0].Instance;
        memory.ChartSeries.Select(series => (series.Name, series.Data.Points.Count)).ShouldBe([("Whole host", 2), ("Whole host", 1), ("Minecraft", 5)]);
        memory.ChartSeries.ShouldAllBe(series => series.Data.Points.All(point => point.HasValue) || series.Name == "Minecraft");
        memory.ChartOptions.ShouldNotBeNull().ChartPalette.ShouldBe([GameDeckTheme.ChartWholeColour, GameDeckTheme.ChartWholeColour, GameDeckTheme.ChartColours[0]]);
        card.FindAll("[data-legend] [data-line]").Select(line => line.TextContent).ShouldBe(["Whole host", "Minecraft"]);
    }

    [Fact]
    public void Offers_average_or_peak_only_for_the_history()
    {
        var card = Show(Sample(0), Sample(1));

        card.FindAll("[data-measures]").ShouldBeEmpty();
        Choose(card, "[data-spans]", "1 h");
        card.FindAll("[data-measures]").ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Shows_a_range_of_the_history_its_averages_or_peaks()
    {
        var minecraft = await AddServerAsync();
        var minute = Now - TimeSpan.FromMinutes(10);
        await History.AddAsync(
        [
            new UsageMinute(minute, null, Gib(8, 12), new UsageFigure(30, 90, TimeSpan.FromMinutes(1))),
            new UsageMinute(minute, minecraft.Id, Gib(4, 6), null),
        ], Cancellation);
        var card = Show([minecraft], Sample(0), Sample(1));

        Choose(card, "[data-spans]", "1 h");

        card.WaitForAssertion(() => card.FindAll("[data-legend] [data-line]").Select(line => line.TextContent).ShouldBe(["Whole host", "Minecraft"]));
        var memory = card.FindComponents<MudChart<double>>()[0].Instance;
        // A point for every step; the host's area only where it was measured.
        memory.ChartSeries[1].Data.Points.Count.ShouldBe(UsageRange.Hour.Steps);
        Drawn(memory.ChartSeries[0]).ShouldBe([8]);
        Drawn(memory.ChartSeries[1]).ShouldBe([4]);
        Drawn(card.FindComponents<MudChart<double>>()[1].Instance.ChartSeries[0]).ShouldBe([30]);

        Choose(card, "[data-measures]", "Peak");

        memory = card.FindComponents<MudChart<double>>()[0].Instance;
        Drawn(memory.ChartSeries[0]).ShouldBe([12]);
        Drawn(memory.ChartSeries[1]).ShouldBe([6]);
        Drawn(card.FindComponents<MudChart<double>>()[1].Instance.ChartSeries[0]).ShouldBe([90]);
    }

    [Fact]
    public async Task Reads_the_history_again_once_a_step_has_passed()
    {
        var card = Show(Sample(0), Sample(1));
        Choose(card, "[data-spans]", "1 h");
        card.WaitForAssertion(() => card.Find("[data-charts-empty]").TextContent.ShouldBe(
            "Nothing is kept for this stretch yet. The panel keeps each minute once it has ended."));

        await History.AddAsync([new UsageMinute(Now, null, Gib(8, 8), null)], Cancellation);
        Panel.Time.Advance(UsageRange.Hour.Step);

        // As when the next sample comes.
        card.Render(parameters => parameters.Add(chart => chart.Samples, [Sample(0), Sample(1), Sample(2)]));

        card.WaitForAssertion(() => card.FindAll("[data-legend] [data-line]").Select(line => line.TextContent).ShouldBe(["Whole host"]));
    }

    private IRenderedComponent<UsageChartsCard> Show(params UsageSample[] samples) => Show([_minecraft], samples);

    private IRenderedComponent<UsageChartsCard> Show(IReadOnlyList<ServerSummary> servers, params UsageSample[] samples) =>
        Render<UsageChartsCard>(parameters => parameters
            .Add(card => card.Samples, samples)
            .Add(card => card.Servers, servers));

    private static void Choose(IRenderedComponent<UsageChartsCard> card, string group, string label) =>
        card.FindAll($"{group} button").Single(button => button.TextContent.Trim() == label).Click();

    /// <summary>The values of the points drawn, without the gaps.</summary>
    private static double[] Drawn(ChartSeries<double> series) =>
        [.. series.Data.Points.Where(point => point.HasValue).Select(point => point.Y)];

    private static UsageFigure Gib(double average, double peak) =>
        new(average * 1024 * 1024 * 1024, peak * 1024 * 1024 * 1024, TimeSpan.FromMinutes(1));

    private async Task<ServerSummary> AddServerAsync()
    {
        var server = new Server(ServerId.New(), "Minecraft", "minecraft", Now);
        await Panel.Provider.GetRequiredService<IServerStore>().AddAsync(server, Cancellation);
        return ServerSummary.Of(server);
    }

    private static UsageSample Sample(int index) => new(
        DateTimeOffset.UnixEpoch.AddSeconds(10 * index),
        new HostSample(MemorySize.FromGibibytes(16), MemorySize.FromGibibytes(8), MemorySize.Zero, Cores: 4, CpuPercent: 30, CpuWaitPercent: 0, MemoryWaitPercent: 0, Load: 1),
        ServersRead: true,
        new Dictionary<ServerId, ServerSample> { [_minecraft.Id] = new(MemorySize.FromGibibytes(5 + index), 20, null) });
}

using Bunit;
using GameDeck.Core;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using GameDeck.Ui.Components.Usage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MudBlazor;
using MudBlazor.Services;

namespace GameDeck.Ui.Tests.Usage;

public sealed class UsageChartsCardTests : BunitContext
{
    private static readonly ServerSummary _minecraft = new(new ServerId(Guid.NewGuid()), "Minecraft", "minecraft", DateTimeOffset.UnixEpoch);

    public UsageChartsCardTests()
    {
        Services.AddMudServices();
        Services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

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

        card.Find("[data-usage-charts] h2").TextContent.ShouldBe("Last 10 minutes");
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
        var card = Show(Sample(0), Sample(1) with { Host = null });

        var memory = card.FindComponents<MudChart<double>>()[0].Instance;
        memory.ChartSeries[0].Data.Points.Select(point => point.HasValue).ShouldBe([true, false]);
        memory.ChartSeries[1].Data.Points.Select(point => point.HasValue).ShouldBe([true, true]);
    }

    private IRenderedComponent<UsageChartsCard> Show(params UsageSample[] samples) =>
        Render<UsageChartsCard>(parameters => parameters
            .Add(card => card.Samples, samples)
            .Add(card => card.Servers, [_minecraft]));

    private static UsageSample Sample(int index) => new(
        DateTimeOffset.UnixEpoch.AddSeconds(10 * index),
        new HostSample(MemorySize.FromGibibytes(16), MemorySize.FromGibibytes(8), MemorySize.Zero, Cores: 4, CpuPercent: 30, CpuWaitPercent: 0, MemoryWaitPercent: 0, Load: 1),
        ServersRead: true,
        new Dictionary<ServerId, ServerSample> { [_minecraft.Id] = new(MemorySize.FromGibibytes(5 + index), 20, null) });
}

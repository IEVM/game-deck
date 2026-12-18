using GameDeck.Core;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using GameDeck.Ui.Usage;

namespace GameDeck.Ui.Tests.Usage;

public sealed class UsageMomentTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 18, 20, 0, 0, TimeSpan.Zero);
    private static readonly ServerId _minecraft = new(Guid.NewGuid());

    [Fact]
    public void A_sample_gives_what_was_in_use_then()
    {
        var sample = new UsageSample(
            _at,
            new HostSample(MemorySize.FromGibibytes(32), MemorySize.FromGibibytes(10), MemorySize.Zero, Cores: 8, CpuPercent: 40, null, null, Load: 2),
            ServersRead: true,
            new Dictionary<ServerId, ServerSample> { [_minecraft] = new(MemorySize.FromGibibytes(6), null, null) });

        var moment = UsageMoment.Of(sample);

        moment.At.ShouldBe(_at);
        moment.Host.ShouldBe(new UsageAmounts(MemorySize.FromGibibytes(10).Bytes, 40));
        moment.Servers[_minecraft].ShouldBe(new UsageAmounts(MemorySize.FromGibibytes(6).Bytes, null));
        UsageMoment.Of(sample with { Host = null }).Host.ShouldBeNull();
    }

    [Theory]
    [InlineData(UsageMeasure.Average, 8, 30)]
    [InlineData(UsageMeasure.Peak, 12, 90)]
    public void A_step_of_the_history_gives_the_figure_chosen(UsageMeasure measure, double memory, double cpu)
    {
        var step = new UsageStep(
            _at,
            new UsageSummary(new UsageFigure(8, 12, TimeSpan.FromMinutes(5)), new UsageFigure(30, 90, TimeSpan.FromMinutes(5))),
            new Dictionary<ServerId, UsageSummary> { [_minecraft] = new(new UsageFigure(8, 12, TimeSpan.FromMinutes(1)), null) });

        var moment = UsageMoment.Of(step, measure);

        moment.Host.ShouldBe(new UsageAmounts(memory, cpu));
        moment.Servers[_minecraft].ShouldBe(new UsageAmounts(memory, null));
        UsageMoment.Of(step with { Host = null }, measure).Host.ShouldBeNull();
    }
}

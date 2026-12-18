using GameDeck.Core.Usage;

namespace GameDeck.Core.Tests.Usage;

public sealed class UsageFigureTests
{
    [Fact]
    public void Combines_by_the_time_each_covers_keeping_the_highest_peak()
    {
        var combined = UsageFigure.Combine(
        [
            new UsageFigure(10, 20, TimeSpan.FromSeconds(60)),
            new UsageFigure(50, 90, TimeSpan.FromSeconds(20)),
        ]);

        combined.ShouldBe(new UsageFigure(20, 90, TimeSpan.FromSeconds(80)));
    }

    [Fact]
    public void Nothing_combines_into_nothing()
    {
        UsageFigure.Combine([]).ShouldBeNull();
        UsageFigure.Combine([new UsageFigure(10, 10, TimeSpan.Zero)]).ShouldBeNull();
    }
}

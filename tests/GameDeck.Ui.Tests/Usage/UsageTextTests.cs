using GameDeck.Ui.Usage;

namespace GameDeck.Ui.Tests.Usage;

public sealed class UsageTextTests
{
    [Theory]
    [InlineData(0, "0 %")]
    [InlineData(0.04, "0 %")]
    [InlineData(0.25, "0.3 %")]
    [InlineData(2.54, "2.5 %")]
    [InlineData(9.96, "10 %")]
    [InlineData(31.25, "31 %")]
    [InlineData(100, "100 %")]
    public void Small_shares_keep_a_decimal_so_they_do_not_read_as_none(double percent, string text) =>
        UsageText.Percent(percent).ShouldBe(text);

    [Theory]
    [InlineData(2.5, "2.5")]
    [InlineData(0.083, "0.08")]
    [InlineData(4, "4")]
    public void Loads_have_at_most_two_decimals(double load, string text) =>
        UsageText.Load(load).ShouldBe(text);
}

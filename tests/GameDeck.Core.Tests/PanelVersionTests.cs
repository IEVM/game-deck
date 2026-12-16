namespace GameDeck.Core.Tests;

public sealed class PanelVersionTests
{
    [Fact]
    public void A_build_without_a_release_is_a_development_build() =>
        PanelVersion.Current.ShouldBe(PanelVersion.Development);
}

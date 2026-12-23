using GameDeck.Ui.GameData;

namespace GameDeck.Ui.Tests.GameData;

public sealed class WorldRestoreTextTests
{
    [Fact]
    public void Says_when_in_the_panels_time_zone()
    {
        var zurich = TimeZoneInfo.CreateCustomTimeZone("Zurich in winter", TimeSpan.FromHours(1), "Zurich in winter", "Zurich in winter");

        WorldRestoreText.When(new DateTimeOffset(2026, 12, 13, 23, 30, 0, TimeSpan.Zero), zurich).ShouldBe("14 Dec 2026 00:30");
    }

    [Theory]
    [InlineData(30, "just now")]
    [InlineData(60, "1 minute ago")]
    [InlineData(59 * 60 + 59, "59 minutes ago")]
    [InlineData(60 * 60, "1 hour ago")]
    [InlineData(23 * 60 * 60, "23 hours ago")]
    [InlineData(24 * 60 * 60, "1 day ago")]
    [InlineData(3 * 24 * 60 * 60 + 5, "3 days ago")]
    public void Says_how_long_ago_roughly(int seconds, string said) =>
        WorldRestoreText.Ago(TimeSpan.FromSeconds(seconds)).ShouldBe(said);

    [Fact]
    public void A_running_server_is_stopped_and_started_again()
    {
        WorldRestoreText.Confirm("13 Dec 2026 09:00", running: true).ShouldBe(
            "Everyone playing on it is disconnected until it is back. The panel will stop it, put back the world from 13 Dec 2026 09:00 and start it again. The world there now becomes an undo point, so this can be undone too.");
    }

    [Fact]
    public void A_server_that_is_off_stays_off()
    {
        WorldRestoreText.Confirm("13 Dec 2026 09:00", running: false).ShouldBe(
            "It stays off. The panel will put back the world from 13 Dec 2026 09:00. The world there now becomes an undo point, so this can be undone too.");
    }
}

using GameDeck.Core.Activity;
using GameDeck.Ui.Accounts;

namespace GameDeck.Ui.Tests.Accounts;

public sealed class ActivityTextTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Every_action_is_put_in_words()
    {
        foreach (var action in Enum.GetValues<ActivityAction>())
        {
            ActivityText.Describe(new ActivityEntry(_now, action, null, "owner", "Minecraft"))
                .ShouldNotBe(action.ToString(), $"{action} has no wording of its own.");
        }
    }

    [Fact]
    public void Details_follow_in_brackets()
    {
        var entry = new ActivityEntry(_now, ActivityAction.ServerStopFailed, null, "owner", "Minecraft", "Docker did not answer.");

        ActivityText.Describe(entry).ShouldBe("Could not stop Minecraft (Docker did not answer.)");
    }
}

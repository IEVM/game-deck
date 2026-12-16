using Bunit;
using GameDeck.Core;
using GameDeck.Testing;
using GameDeck.Ui.Components.Layout;
using GameDeck.Ui.Tests.Pages;

namespace GameDeck.Ui.Tests.Layout;

public sealed class NavMenuTests : PageTests
{
    [Fact]
    public void Those_signed_in_see_the_release()
    {
        var menu = Render<NavMenu>();

        menu.Find(".gd-nav-version").TextContent.ShouldBe($"GameDeck {PanelVersion.Current}");
    }

    [Fact]
    public async Task Only_the_owner_finds_the_updates()
    {
        Render<NavMenu>().Find("a[href=updates]").TextContent.ShouldBe("Updates");

        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await SignInAsync(friend);

        Render<NavMenu>().FindAll("a[href=updates]").ShouldBeEmpty();
    }

    [Fact]
    public void Others_do_not()
    {
        SignOut();

        var menu = Render<NavMenu>();

        menu.FindAll(".gd-nav-version").ShouldBeEmpty();
    }
}

using Bunit;
using GameDeck.Core;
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
    public void Others_do_not()
    {
        SignOut();

        var menu = Render<NavMenu>();

        menu.FindAll(".gd-nav-version").ShouldBeEmpty();
    }
}

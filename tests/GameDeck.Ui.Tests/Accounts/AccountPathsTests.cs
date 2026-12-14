using GameDeck.Ui.Accounts;

namespace GameDeck.Ui.Tests.Accounts;

public sealed class AccountPathsTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/users")]
    [InlineData("/servers/valheim?tab=logs")]
    public void Paths_on_this_site_are_kept(string returnUrl)
    {
        AccountPaths.SafeReturnUrl(returnUrl).ShouldBe(returnUrl);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("users")]
    [InlineData("https://evil.example/")]
    [InlineData("//evil.example/")]
    [InlineData("/\\evil.example/")]
    [InlineData("/\t/evil.example/")]
    [InlineData("/\n/evil.example/")]
    [InlineData("/ /evil.example/")]
    public void Anything_else_becomes_the_home_page(string? returnUrl)
    {
        AccountPaths.SafeReturnUrl(returnUrl).ShouldBe("/");
    }
}

using GameDeck.Testing;
using GameDeck.Web.Accounts;

namespace GameDeck.Web.Tests;

public sealed class OwnerResetTests : IAsyncLifetime
{
    private readonly PanelFactory _panel = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _panel.DisposeAsync();

    [Fact]
    public async Task The_owner_signs_in_with_the_printed_password_then_chooses_one_and_adds_an_app_again()
    {
        await _panel.CreateOwnerAsync();
        var output = new StringWriter();

        var exitCode = await OwnerReset.RunAsync(_panel.Services, output, TextWriter.Null);

        exitCode.ShouldBe(0);
        var password = output.ToString().Split('\n').Last(line => line.StartsWith("    ", StringComparison.Ordinal)).Trim();
        output.ToString().ShouldContain($"Sign in as {PanelFactory.OwnerName} with this password.");

        var browser = _panel.CreateBrowser();
        var refused = await SignInAsync(browser, PanelFactory.OwnerPassword);
        refused.Path.ShouldBe("/account/sign-in");

        // No authenticator code is asked for: the owner chooses a password, then adds an app.
        var passwordPage = await SignInAsync(browser, password);
        passwordPage.Path.ShouldBe("/account/password");
        var twoFactor = await browser.SubmitAsync(passwordPage, "change-password", new Dictionary<string, string>
        {
            ["Input.CurrentPassword"] = password,
            ["Input.NewPassword"] = "the owner's new long password",
            ["Input.ConfirmPassword"] = "the owner's new long password",
        }, Cancellation);
        twoFactor.Path.ShouldBe("/account/two-factor");

        var activity = await browser.OpenAsync("/activity", Cancellation);
        activity.Path.ShouldBe("/account/two-factor");
    }

    [Fact]
    public async Task A_panel_without_an_owner_says_how_to_set_it_up_instead()
    {
        var error = new StringWriter();

        var exitCode = await OwnerReset.RunAsync(_panel.Services, TextWriter.Null, error);

        exitCode.ShouldBe(1);
        error.ToString().ShouldContain("enter the setup code");
    }

    private static async Task<Page> SignInAsync(Browser browser, string password)
    {
        var signIn = await browser.OpenAsync("/account/sign-in", Cancellation);
        return await browser.SubmitAsync(signIn, "sign-in", new Dictionary<string, string>
        {
            ["Input.UserName"] = PanelFactory.OwnerName,
            ["Input.Password"] = password,
        }, Cancellation);
    }
}

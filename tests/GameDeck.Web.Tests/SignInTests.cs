using System.Net;
using GameDeck.Core;
using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Web.Tests;

public sealed class SignInTests : IAsyncLifetime
{
    private readonly PanelFactory _panel = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _panel.DisposeAsync();

    [Fact]
    public async Task Pages_send_visitors_who_are_not_signed_in_to_the_sign_in_page()
    {
        await _panel.CreateOwnerAsync();
        using var client = _panel.CreateClientWithoutRedirects();

        using var response = await client.GetAsync(new Uri("/users", UriKind.Relative), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.PathAndQuery.ShouldBe("/account/sign-in?ReturnUrl=%2Fusers");
    }

    [Fact]
    public async Task A_fresh_panel_asks_for_setup_and_the_owner_must_add_two_factor_first()
    {
        var browser = _panel.CreateBrowser();

        var setup = await browser.OpenAsync("/", Cancellation);
        setup.Path.ShouldBe("/account/setup");

        var twoFactor = await browser.SubmitAsync(setup, "setup", new Dictionary<string, string>
        {
            ["Input.SetupCode"] = SetupCode(),
            ["Input.UserName"] = "lukas",
            ["Input.Password"] = "correct horse battery staple",
            ["Input.ConfirmPassword"] = "correct horse battery staple",
        }, Cancellation);
        twoFactor.Path.ShouldBe("/account/two-factor");
        twoFactor.Text.ShouldContain("The owner account needs it");

        // Every other page sends the owner back here until two-factor is on.
        (await browser.OpenAsync("/users", Cancellation)).Path.ShouldBe("/account/two-factor");

        var key = twoFactor.Document.QuerySelector(".gd-shared-key")!.TextContent;
        var recoveryCodes = await browser.SubmitAsync(twoFactor, "enable-two-factor", new Dictionary<string, string>
        {
            ["Input.Code"] = Totp.Compute(key, DateTimeOffset.UtcNow),
        }, Cancellation);
        recoveryCodes.Text.ShouldContain("Save your recovery codes");
        recoveryCodes.Document.QuerySelectorAll(".gd-recovery-codes li").Length.ShouldBe(10);

        var users = await browser.OpenAsync("/users", Cancellation);
        users.Path.ShouldBe("/users");
        users.Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_wrong_setup_code_creates_nothing()
    {
        var browser = _panel.CreateBrowser();
        var setup = await browser.OpenAsync("/account/setup", Cancellation);

        var refused = await browser.SubmitAsync(setup, "setup", new Dictionary<string, string>
        {
            ["Input.SetupCode"] = "AAAAA-AAAAA-AAAAA",
            ["Input.UserName"] = "mallory",
            ["Input.Password"] = "correct horse battery staple",
            ["Input.ConfirmPassword"] = "correct horse battery staple",
        }, Cancellation);

        refused.Text.ShouldContain("That setup code is not right");
        refused.Document.QuerySelectorAll("input[type=password]").Length.ShouldBe(2);
        refused.Document.QuerySelectorAll("input[type=password]").ShouldAllBe(input => string.IsNullOrEmpty(input.GetAttribute("value")));
        (await browser.OpenAsync("/", Cancellation)).Path.ShouldBe("/account/setup");
    }

    [Fact]
    public async Task A_refused_sign_in_keeps_the_user_name_but_never_sends_the_password_back()
    {
        await _panel.CreateOwnerAsync();
        var browser = _panel.CreateBrowser();

        var refused = await SignInAsync(browser, PanelFactory.OwnerName, "not the password");

        refused.Text.ShouldContain("Wrong user name or password");
        refused.Document.QuerySelector("#user-name")!.GetAttribute("value").ShouldBe(PanelFactory.OwnerName);
        refused.Document.QuerySelector("#password")!.GetAttribute("value").ShouldBeNullOrEmpty();
    }

    [Fact]
    public async Task The_owner_signs_in_with_password_and_authenticator_code()
    {
        var key = await _panel.CreateOwnerAsync();
        var browser = _panel.CreateBrowser();

        var codePage = await SignInAsync(browser, PanelFactory.OwnerName, PanelFactory.OwnerPassword, returnUrl: "/activity");
        codePage.Path.ShouldBe("/account/sign-in/two-factor");

        var wrong = await browser.SubmitAsync(codePage, "sign-in-two-factor", new Dictionary<string, string> { ["Input.Code"] = "000000" }, Cancellation);
        wrong.Text.ShouldContain("That code is not right");

        var activity = await browser.SubmitAsync(wrong, "sign-in-two-factor", new Dictionary<string, string>
        {
            ["Input.Code"] = Totp.Compute(key, DateTimeOffset.UtcNow),
        }, Cancellation);
        activity.Path.ShouldBe("/activity");
        activity.Text.ShouldContain("Failed to sign in as lukas (Wrong two-factor code)");
        activity.Text.ShouldContain("Signed in");
    }

    [Fact]
    public async Task A_recovery_code_replaces_the_authenticator_once()
    {
        await _panel.CreateOwnerAsync();
        var browser = _panel.CreateBrowser();
        var codes = await RecoveryCodesAsync();

        var codePage = await SignInAsync(browser, PanelFactory.OwnerName, PanelFactory.OwnerPassword);
        var recovery = await browser.OpenAsync("/account/sign-in/recovery", Cancellation);
        var home = await browser.SubmitAsync(recovery, "sign-in-recovery", new Dictionary<string, string> { ["Input.Code"] = codes[0] }, Cancellation);

        codePage.Path.ShouldBe("/account/sign-in/two-factor");
        home.Path.ShouldBe("/");
        home.Text.ShouldContain("Signed in as lukas");
    }

    [Fact]
    public async Task A_friend_replaces_the_temporary_password_and_cannot_open_owner_pages()
    {
        await _panel.CreateOwnerAsync();
        var temporary = await _panel.CreateFriendAsync("anna");
        var browser = _panel.CreateBrowser();

        var passwordPage = await SignInAsync(browser, "anna", temporary);
        passwordPage.Path.ShouldBe("/account/password");
        passwordPage.Text.ShouldContain("Choose your own before you continue");
        (await browser.OpenAsync("/", Cancellation)).Path.ShouldBe("/account/password");

        var home = await browser.SubmitAsync(passwordPage, "change-password", new Dictionary<string, string>
        {
            ["Input.CurrentPassword"] = temporary,
            ["Input.NewPassword"] = "anna's own long password",
            ["Input.ConfirmPassword"] = "anna's own long password",
        }, Cancellation);
        home.Path.ShouldBe("/");
        home.Text.ShouldNotContain("Users");

        var users = await browser.OpenAsync("/users", Cancellation);
        users.Path.ShouldBe("/account/access-denied");
        users.Text.ShouldContain("This page is for the owner");
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        await _panel.CreateOwnerAsync();
        var temporary = await _panel.CreateFriendAsync("anna");
        var browser = _panel.CreateBrowser();

        for (var attempt = 1; attempt < 5; attempt++)
        {
            (await SignInAsync(browser, "anna", "not the password")).Text.ShouldContain("Wrong user name or password");
        }

        (await SignInAsync(browser, "anna", "not the password")).Text.ShouldContain("locked for 15 minutes");
        var locked = await SignInAsync(browser, "anna", temporary);

        locked.Path.ShouldBe("/account/sign-in");
        locked.Text.ShouldContain("locked for 15 minutes");
        var latest = await LatestActivityAsync();
        latest.Action.ShouldBe(ActivityAction.LockedOut);
        latest.SubjectName.ShouldBe("anna");
    }

    [Fact]
    public async Task A_lockout_ends_after_fifteen_minutes()
    {
        await _panel.CreateOwnerAsync();
        var temporary = await _panel.CreateFriendAsync("anna");
        var browser = _panel.CreateBrowser();

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await SignInAsync(browser, "anna", "not the password");
        }

        _panel.Clock.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
        (await SignInAsync(browser, "anna", temporary)).Text.ShouldContain("locked for 15 minutes");

        _panel.Clock.Advance(TimeSpan.FromSeconds(2));
        (await SignInAsync(browser, "anna", temporary)).Path.ShouldBe("/account/password");
    }

    [Fact]
    public async Task Resetting_a_password_signs_the_account_out_everywhere_within_a_minute() =>
        await ShouldSignOutWithinAMinuteAsync(async (accounts, owner, anna) => await accounts.ResetPasswordAsync(owner, anna));

    [Fact]
    public async Task Disabling_an_account_signs_it_out_everywhere_within_a_minute() =>
        await ShouldSignOutWithinAMinuteAsync((accounts, owner, anna) => accounts.DisableAsync(owner, anna));

    [Fact]
    public async Task Remember_me_keeps_the_browser_signed_in_for_fourteen_days_and_across_restarts()
    {
        await _panel.CreateOwnerAsync();
        var temporary = await _panel.CreateFriendAsync("anna");
        var cookies = new CookieContainer();

        await SignInAsync(_panel.CreateBrowser(cookies), "anna", temporary, rememberMe: true);

        SignInCookie(cookies).Expires.ToUniversalTime().ShouldBe(_panel.Clock.GetUtcNow().UtcDateTime.AddDays(14), TimeSpan.FromSeconds(1));

        // The keys that protect the cookie are in the database, so an update or a reboot
        // does not sign anyone out.
        await using var restarted = await _panel.RestartAsync();
        (await restarted.CreateBrowser(cookies).OpenAsync("/account/password", Cancellation)).Path.ShouldBe("/account/password");
    }

    [Fact]
    public async Task Without_remember_me_the_sign_in_ends_with_the_browser_session()
    {
        await _panel.CreateOwnerAsync();
        var temporary = await _panel.CreateFriendAsync("anna");
        var cookies = new CookieContainer();

        await SignInAsync(_panel.CreateBrowser(cookies), "anna", temporary);

        // No expiry date: the browser forgets the cookie when it closes.
        SignInCookie(cookies).Expires.ShouldBe(DateTime.MinValue);
    }

    [Theory]
    [InlineData("//evil.example/")]
    [InlineData("https://evil.example/")]
    [InlineData("/\\evil.example/")]
    public async Task Signing_in_never_continues_to_another_site(string returnUrl)
    {
        await _panel.CreateOwnerAsync();
        var temporary = await _panel.CreateFriendAsync("anna");
        var browser = _panel.CreateBrowser();

        var page = await SignInAsync(browser, "anna", temporary, returnUrl);

        page.Url.Host.ShouldBe("localhost");
    }

    [Fact]
    public async Task The_sign_in_cookie_is_https_only_and_hidden_from_scripts()
    {
        await _panel.CreateOwnerAsync();
        var temporary = await _panel.CreateFriendAsync("anna");
        using var client = _panel.CreateClientWithoutRedirects();
        var browser = new Browser(client);
        var signIn = await browser.OpenAsync("/account/sign-in", Cancellation);
        var form = signIn.Document.QuerySelector("form")!;
        var token = form.QuerySelector("input[name=__RequestVerificationToken]")!.GetAttribute("value")!;

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "sign-in",
            ["__RequestVerificationToken"] = token,
            ["Input.UserName"] = "anna",
            ["Input.Password"] = temporary,
        });
        using var response = await client.PostAsync(new Uri("/account/sign-in", UriKind.Relative), content, Cancellation);

        var cookie = response.Headers.GetValues("Set-Cookie").Single(header => header.StartsWith("__Host-GameDeck=", StringComparison.Ordinal));
        cookie.ShouldContain("secure", Case.Insensitive);
        cookie.ShouldContain("httponly", Case.Insensitive);
        cookie.ShouldContain("samesite=lax", Case.Insensitive);
    }

    [Fact]
    public async Task Signing_out_without_the_form_token_is_refused()
    {
        await _panel.CreateOwnerAsync();
        var temporary = await _panel.CreateFriendAsync("anna");
        var browser = _panel.CreateBrowser();
        await SignInAsync(browser, "anna", temporary);

        using var content = new FormUrlEncodedContent([]);
        using var response = await browser.Client.PostAsync(new Uri("/account/sign-out", UriKind.Relative), content, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await browser.OpenAsync("/account/password", Cancellation)).Path.ShouldBe("/account/password");
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        await _panel.CreateOwnerAsync();
        var temporary = await _panel.CreateFriendAsync("anna");
        var browser = _panel.CreateBrowser();
        var passwordPage = await SignInAsync(browser, "anna", temporary);

        // The menu's sign-out form is on interactive pages; the antiforgery token is the same.
        var token = passwordPage.Document.QuerySelector("input[name=__RequestVerificationToken]")!.GetAttribute("value")!;
        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token });
        using var response = await browser.Client.PostAsync(new Uri("/account/sign-out", UriKind.Relative), content, Cancellation);

        response.RequestMessage!.RequestUri!.AbsolutePath.ShouldBe("/account/sign-in");
        (await browser.OpenAsync("/account/password", Cancellation)).Path.ShouldBe("/account/sign-in");
    }

    private static async Task<Page> SignInAsync(
        Browser browser,
        string userName,
        string password,
        string? returnUrl = null,
        bool rememberMe = false)
    {
        var path = returnUrl is null ? "/account/sign-in" : $"/account/sign-in?ReturnUrl={Uri.EscapeDataString(returnUrl)}";
        var signIn = await browser.OpenAsync(path, Cancellation);
        var fields = new Dictionary<string, string>
        {
            ["Input.UserName"] = userName,
            ["Input.Password"] = password,
        };
        if (rememberMe)
        {
            fields["Input.RememberMe"] = "true";
        }

        return await browser.SubmitAsync(signIn, "sign-in", fields, Cancellation);
    }

    private async Task ShouldSignOutWithinAMinuteAsync(Func<AccountManagement, Actor, UserId, Task<Result>> change)
    {
        await _panel.CreateOwnerAsync();
        var temporary = await _panel.CreateFriendAsync("anna");
        var browser = _panel.CreateBrowser();
        await SignInAsync(browser, "anna", temporary);

        await _panel.ManageAsync("anna", change);

        // The cookie is checked against the database once a minute, not on every request.
        (await browser.OpenAsync("/account/password", Cancellation)).Path.ShouldBe("/account/password");
        _panel.Clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));
        (await browser.OpenAsync("/account/password", Cancellation)).Path.ShouldBe("/account/sign-in");
    }

    private static Cookie SignInCookie(CookieContainer cookies) =>
        cookies.GetCookies(new Uri("https://localhost"))["__Host-GameDeck"].ShouldNotBeNull();

    private async Task<ActivityEntry> LatestActivityAsync() =>
        (await _panel.Services.GetRequiredService<IActivityLog>().ListRecentAsync(1, Cancellation)).Single();

    private string SetupCode() =>
        _panel.Services.GetRequiredService<SetupCode>().Value;

    private async Task<IReadOnlyList<string>> RecoveryCodesAsync()
    {
        await using var scope = _panel.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var owner = await users.FindByNameAsync(PanelFactory.OwnerName);
        var security = scope.ServiceProvider.GetRequiredService<AccountSecurity>();
        return (await security.CreateRecoveryCodesAsync(Actor.ForUser(owner!.UserId), Cancellation)).Value;
    }
}

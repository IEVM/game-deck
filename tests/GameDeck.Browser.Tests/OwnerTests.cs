using GameDeck.Testing;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace GameDeck.Browser.Tests;

/// <summary>
/// The release image in a real browser: what tests with a simulated browser cannot see,
/// such as scripts that do not load, a content security policy that blocks them, or a
/// connection that never makes the pages interactive.
/// </summary>
public sealed class OwnerTests
{
    private const string Password = "a browser test password";

    [Fact]
    public async Task Owner_sets_up_the_panel_and_saves_the_update_schedule()
    {
        var panel = BrowserPanel.FromEnvironment();
        await using var opened = await panel.OpenAsync();
        var page = opened.Page;
        var problems = WatchForProblems(page);

        await CreateOwnerAsync(page, panel.SetupCode);
        await TurnOnTwoFactorAsync(page);
        await TurnOnUpdateChecksAsync(page);

        await Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync();
        problems.ShouldBeEmpty();
    }

    private static async Task CreateOwnerAsync(IPage page, string setupCode)
    {
        await page.GotoAsync("/");
        await Expect(page).ToHaveURLAsync("/account/setup");

        await page.GetByLabel("Setup code").FillAsync(setupCode);
        await page.GetByLabel("Your user name").FillAsync("owner");
        await page.GetByLabel("Password (at least 12 characters)").FillAsync(Password);
        await page.GetByLabel("Password again").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Create owner account" }).ClickAsync();

        await Expect(page).ToHaveURLAsync("/account/two-factor");
    }

    private static async Task TurnOnTwoFactorAsync(IPage page)
    {
        var sharedKey = await page.Locator(".gd-shared-key").TextContentAsync();
        await page.GetByLabel("Code from the app").FillAsync(Totp.Compute(sharedKey!, DateTimeOffset.UtcNow));
        await page.GetByRole(AriaRole.Button, new() { Name = "Turn on" }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Save your recovery codes" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "I saved them, continue" }).ClickAsync();
        await Expect(page).ToHaveURLAsync("/");
        await InteractiveAsync(page);
    }

    private static async Task TurnOnUpdateChecksAsync(IPage page)
    {
        // Opened, not followed from the menu: a link followed while the page connects can
        // change the address yet leave Blazor's router on the page before, as it once did
        // in CI. This test is about the schedule, not about following links.
        await page.GotoAsync("/updates");
        var checks = await InteractiveChecksAsync(page);
        await Expect(checks).Not.ToBeCheckedAsync();

        await checks.CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(page.Locator("[data-saved]")).ToHaveTextAsync("Saved.");

        // Saved, not only shown: a new page reads it back.
        await page.ReloadAsync();
        await Expect(await InteractiveChecksAsync(page)).ToBeCheckedAsync();
    }

    /// <summary>The switch for hourly checks, once the page answers clicks.</summary>
    private static async Task<ILocator> InteractiveChecksAsync(IPage page)
    {
        await InteractiveAsync(page);
        return page.GetByLabel("Check for new releases every hour");
    }

    /// <summary>Waits until the page answers clicks, which it does once it has connected.</summary>
    private static Task InteractiveAsync(IPage page) => Expect(page.Locator("[data-interactive]")).ToBeAttachedAsync();

    /// <summary>
    /// Collects what goes wrong on the page that a user would not necessarily see: errors
    /// in its scripts or reported by the browser, such as a script the content security
    /// policy blocked, and requests the panel answered with an error.
    /// </summary>
    private static List<string> WatchForProblems(IPage page)
    {
        var problems = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                problems.Add($"Console: {message.Text} ({message.Location})");
            }
        };
        page.PageError += (_, error) => problems.Add($"Script: {error}");
        page.RequestFailed += (_, request) =>
        {
            // Given up by the browser itself, as when the test opens the next page.
            if (request.Failure != "net::ERR_ABORTED")
            {
                problems.Add($"Failed: {request.Method} {request.Url}: {request.Failure}");
            }
        };
        page.Response += (_, response) =>
        {
            if (response.Status >= 400)
            {
                problems.Add($"Answered {response.Status}: {response.Request.Method} {response.Url}");
            }
        };
        return problems;
    }
}

using Microsoft.Playwright;

namespace GameDeck.Browser.Tests;

/// <summary>
/// A fresh panel that is already running, as .github/scripts/test-browser.sh starts one from
/// the release image, and the browser to open it in. The script says where through
/// environment variables; without them the tests are skipped.
/// </summary>
internal sealed class BrowserPanel
{
    // Playwright's five seconds are short for a panel that has just started, on a shared
    // CI machine, which runs everything for the first time.
    static BrowserPanel() => Assertions.SetDefaultExpectTimeout(15_000);

    private BrowserPanel(Uri address, string setupCode, string? chromium, string? host)
    {
        Address = address;
        SetupCode = setupCode;
        Chromium = chromium;
        Host = host;
    }

    /// <summary>The panel as its users reach it, over HTTPS.</summary>
    public Uri Address { get; }

    /// <summary>The code the panel logged, which lets the first account be created.</summary>
    public string SetupCode { get; }

    /// <summary>Chromium's executable; Playwright's own browser when not given.</summary>
    private string? Chromium { get; }

    /// <summary>Where the address's host is, when no DNS server knows it.</summary>
    private string? Host { get; }

    /// <summary>The panel the environment names; skips the test when it names none.</summary>
    public static BrowserPanel FromEnvironment()
    {
        var address = Environment.GetEnvironmentVariable("GAMEDECK_BROWSER_URL");
        var setupCode = Environment.GetEnvironmentVariable("GAMEDECK_BROWSER_SETUP_CODE");
        Assert.SkipWhen(
            string.IsNullOrEmpty(address) || string.IsNullOrEmpty(setupCode),
            "Needs a running panel: run .github/scripts/test-browser.sh.");

        return new BrowserPanel(
            new Uri(address!),
            setupCode!,
            Environment.GetEnvironmentVariable("GAMEDECK_BROWSER_CHROMIUM"),
            Environment.GetEnvironmentVariable("GAMEDECK_BROWSER_HOST"));
    }

    /// <summary>Opens a page in a new browser, which goes away with the returned scope.</summary>
    public async Task<OpenedPage> OpenAsync()
    {
        var playwright = await Playwright.CreateAsync();
        try
        {
            var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                ExecutablePath = Chromium,
                Args = Host is null ? [] : [$"--host-resolver-rules=MAP {Address.Host} {Host}"],
            });

            // The test proxy's certificate comes from an authority of its own, which the
            // browser does not know; tailscale serve's comes from Let's Encrypt.
            var context = await browser.NewContextAsync(new BrowserNewContextOptions { IgnoreHTTPSErrors = true, BaseURL = Address.ToString() });
            return new OpenedPage(playwright, await context.NewPageAsync());
        }
        catch
        {
            playwright.Dispose();
            throw;
        }
    }
}

/// <summary>A page and the browser it is open in, which closes when disposed.</summary>
internal sealed class OpenedPage(IPlaywright playwright, IPage page) : IAsyncDisposable
{
    public IPage Page { get; } = page;

    public async ValueTask DisposeAsync()
    {
        await Page.Context.Browser!.CloseAsync();
        playwright.Dispose();
    }
}

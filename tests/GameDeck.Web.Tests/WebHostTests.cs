using System.Net;
using System.Text.Json;
using GameDeck.Core.Accounts;
using GameDeck.Core.Servers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyModel;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GameDeck.Web.Tests;

public sealed class WebHostTests : IAsyncLifetime
{
    private readonly PanelFactory _panel = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _panel.DisposeAsync();

    [Fact]
    public async Task Sign_in_page_is_served_without_an_environment_banner()
    {
        await _panel.CreateOwnerAsync();
        var browser = _panel.CreateBrowser();

        var page = await browser.OpenAsync("/account/sign-in", TestContext.Current.CancellationToken);

        page.Status.ShouldBe(HttpStatusCode.OK);
        page.Document.Title.ShouldBe("Sign in · GameDeck");
        page.Document.QuerySelector(".environment-banner").ShouldBeNull();
    }

    [Fact]
    public async Task Every_script_and_style_sheet_a_page_names_is_served()
    {
        // Pages render without them, but without Blazor's script, which the SDK adds only to
        // hosts that have components of their own, not a button on them works.
        await _panel.CreateOwnerAsync();
        var browser = _panel.CreateBrowser();
        var page = await browser.OpenAsync("/account/sign-in", TestContext.Current.CancellationToken);
        var assets = page.Document.QuerySelectorAll("script[src]").Select(script => script.GetAttribute("src")!)
            .Concat(page.Document.QuerySelectorAll("link[rel=stylesheet]").Select(link => link.GetAttribute("href")!))
            .ToList();
        using var client = _panel.CreateClientWithoutRedirects();

        assets.ShouldContain(asset => asset.StartsWith("_framework/blazor.web.", StringComparison.Ordinal), "Blazor's script, under its fingerprinted name");
        foreach (var asset in assets)
        {
            // Relative to the page's base, which is the root.
            using var response = await client.GetAsync(new Uri("/" + asset, UriKind.Relative), TestContext.Current.CancellationToken);

            response.StatusCode.ShouldBe(HttpStatusCode.OK, asset);
            response.Content.Headers.ContentType?.MediaType.ShouldBe(asset.EndsWith(".css", StringComparison.Ordinal) ? "text/css" : "text/javascript", asset);
        }
    }

    [Fact]
    public async Task A_page_that_sends_the_visitor_elsewhere_sends_nothing_else()
    {
        using var client = _panel.CreateClientWithoutRedirects();

        // A fresh panel has no owner to sign in yet.
        using var response = await client.GetAsync(new Uri("/account/sign-in", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.AbsolutePath.ShouldBe("/account/setup");
        // Only Blazor's markers come along, such as its encrypted component state, not the page.
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldNotContain("<html", Case.Insensitive);
        body.ShouldNotContain("Sign in");
    }

    [Fact]
    public void The_host_stops_rendering_a_page_that_sends_the_visitor_elsewhere()
    {
        // Unless this switch is on, NavigateTo ends server rendering; with it, the page
        // renders on and goes out with the redirect. It is in the host's runtime config, and
        // tests run under their own, so this reads the one the host runs with.
        var path = Path.ChangeExtension(typeof(Program).Assembly.Location, ".runtimeconfig.json");
        using var config = JsonDocument.Parse(File.ReadAllText(path));

        config.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties").EnumerateObject()
            .Select(property => property.Name)
            .ShouldNotContain("Microsoft.AspNetCore.Components.Endpoints.NavigationManager.DisableThrowNavigationException");
    }

    [Fact]
    public async Task A_fresh_panel_logs_its_setup_code_until_it_has_an_owner()
    {
        var setupCode = _panel.Services.GetRequiredService<SetupCode>().Value;

        _panel.Logs.GetSnapshot().ShouldContain(record =>
            record.Level == LogLevel.Warning && record.Message.Contains(setupCode, StringComparison.Ordinal));

        await _panel.CreateOwnerAsync();
        await using var restarted = await _panel.RestartAsync();

        restarted.Logs.GetSnapshot().ShouldNotContain(record => record.Message.Contains("setup code", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Stopping_lets_running_server_operations_finish()
    {
        using var client = _panel.CreateClient();

        _panel.Services.GetRequiredService<IOptions<HostOptions>>().Value.ShutdownTimeout.ShouldBe(ServerOperations.DrainTime);
    }

    [Fact]
    public void The_database_is_created_in_the_data_directory()
    {
        using var client = _panel.CreateClient();

        File.Exists(Path.Combine(_panel.DataDirectory.FullName, "gamedeck.db")).ShouldBeTrue();
    }

    [Fact]
    public void Production_host_ships_neither_the_simulation_nor_the_playground()
    {
        // The host's dependency manifest lists every project it ships with, including
        // transitive ones, whether or not their types are used. The playground's sign-in
        // shortcut lives in GameDeck.Playground, so the production host cannot skip
        // signing in, whatever its settings say.
        var shipped = DependencyContext.Load(typeof(Program).Assembly)?.RuntimeLibraries
            .Select(library => library.Name)
            .ToList();

        shipped.ShouldNotBeNull();
        shipped.ShouldContain("GameDeck.Infrastructure", "the manifest should list the host's projects; if not, this test proves nothing");
        shipped.ShouldNotContain("GameDeck.Simulation");
        shipped.ShouldNotContain("GameDeck.Playground");
    }
}

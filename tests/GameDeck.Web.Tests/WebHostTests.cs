using System.Net;
using Microsoft.Extensions.DependencyModel;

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

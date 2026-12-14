using System.Net;
using Microsoft.Extensions.DependencyModel;

namespace GameDeck.Web.Tests;

public sealed class WebHostTests : IAsyncLifetime
{
    private readonly PanelFactory _panel = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _panel.DisposeAsync();

    [Fact]
    public async Task Home_page_is_served_without_an_environment_banner()
    {
        using var client = _panel.CreateClient();

        using var response = await client.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain("<title>GameDeck</title>");
        html.ShouldNotContain("environment-banner");
    }

    [Fact]
    public void The_database_is_created_in_the_data_directory()
    {
        using var client = _panel.CreateClient();

        File.Exists(Path.Combine(_panel.DataDirectory.FullName, "gamedeck.db")).ShouldBeTrue();
    }

    [Fact]
    public void Production_host_does_not_ship_the_simulation()
    {
        // The host's dependency manifest lists every project it ships with, including
        // transitive ones, whether or not their types are used.
        var shipped = DependencyContext.Load(typeof(Program).Assembly)?.RuntimeLibraries
            .Select(library => library.Name)
            .ToList();

        shipped.ShouldNotBeNull();
        shipped.ShouldContain("GameDeck.Infrastructure", "the manifest should list the host's projects; if not, this test proves nothing");
        shipped.ShouldNotContain("GameDeck.Simulation");
    }
}

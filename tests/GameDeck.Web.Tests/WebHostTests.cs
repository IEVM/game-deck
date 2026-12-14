using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyModel;

namespace GameDeck.Web.Tests;

public sealed class WebHostTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Home_page_is_served_without_an_environment_banner()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain("<title>GameDeck</title>");
        html.ShouldNotContain("environment-banner");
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

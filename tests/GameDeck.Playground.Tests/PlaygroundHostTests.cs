using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GameDeck.Playground.Tests;

public sealed class PlaygroundHostTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Home_page_is_served_with_the_playground_banner()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/", UriKind.Relative), TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        html.ShouldContain("<title>GameDeck</title>");
        html.ShouldContain("""<p class="environment-banner" role="note">Playground: every server here is simulated.""");
    }
}

using GameDeck.Testing;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GameDeck.Playground.Tests;

public sealed class PlaygroundHostTests : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> _playground = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _playground.DisposeAsync();

    [Fact]
    public async Task A_fresh_playground_asks_for_setup_under_the_playground_banner()
    {
        var client = _playground.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        var page = await new Browser(client).OpenAsync("/", TestContext.Current.CancellationToken);

        page.Path.ShouldBe("/account/setup");
        page.Document.QuerySelector(".environment-banner")!.TextContent.ShouldContain("Playground: every server here is simulated.");
    }
}

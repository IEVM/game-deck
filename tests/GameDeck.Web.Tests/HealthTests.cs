using System.Net;
using GameDeck.Persistence;
using GameDeck.Web.Health;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GameDeck.Web.Tests;

public sealed class HealthTests : IAsyncLifetime
{
    private readonly PanelFactory _panel = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _panel.DisposeAsync();

    [Fact]
    public async Task The_panel_says_it_is_healthy_to_anyone_and_nothing_more()
    {
        using var client = _panel.CreateClient();

        using var response = await client.GetAsync(HealthProbe.Path, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe("Healthy");
        (await HealthProbe.IsHealthyAsync(client, Cancellation)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_database_that_does_not_answer_is_unhealthy()
    {
        var unreachable = new DbContextOptionsBuilder<GameDeckDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_panel.DataDirectory.FullName, "missing", "gamedeck.db")};Mode=ReadOnly")
            .Options;
        var check = new DatabaseHealthCheck(new PooledDbContextFactory<GameDeckDbContext>(unreachable));

        var result = await check.CheckHealthAsync(new HealthCheckContext(), Cancellation);

        result.Status.ShouldBe(HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task The_probe_says_unhealthy_when_the_panel_answers_so_or_not_at_all()
    {
        using var unhealthy = new HttpClient(new Answering(HttpStatusCode.ServiceUnavailable)) { BaseAddress = new Uri("http://localhost/") };
        using var silent = new HttpClient { BaseAddress = new Uri("http://localhost:1/") };

        (await HealthProbe.IsHealthyAsync(unhealthy, Cancellation)).ShouldBeFalse();
        (await HealthProbe.IsHealthyAsync(silent, Cancellation)).ShouldBeFalse();
    }

    private sealed class Answering(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status));
    }
}

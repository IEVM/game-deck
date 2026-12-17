using System.Net;
using System.Text.RegularExpressions;
using GameDeck.Simulation.Containers;
using GameDeck.Web.Health;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.Extensions.Time.Testing;

namespace GameDeck.Web.Tests;

public sealed class PanelVerificationTests : IAsyncLifetime
{
    private readonly PanelFactory _panel = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _panel.DisposeAsync();

    [Fact]
    public async Task A_fresh_panel_works()
    {
        using var client = Client();

        (await PanelVerification.CheckPagesAsync(client, Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_panel_with_an_owner_works()
    {
        await _panel.CreateOwnerAsync();
        using var client = Client();

        (await PanelVerification.CheckPagesAsync(client, Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_panel_that_does_not_serve_Blazors_script_does_not_work()
    {
        using var client = Client(new Answering(path => path.StartsWith("/_framework/", StringComparison.Ordinal), HttpStatusCode.NotFound));

        var problems = await PanelVerification.CheckPagesAsync(client, Cancellation);

        problems.ShouldHaveSingleItem().ShouldStartWith("The panel does not serve _framework/blazor.web.");
    }

    [Fact]
    public async Task A_panel_whose_pages_name_no_Blazor_script_does_not_work()
    {
        using var client = Client(new WithoutScripts());

        var problems = await PanelVerification.CheckPagesAsync(client, Cancellation);

        problems.ShouldHaveSingleItem().ShouldBe("The panel's first page, /account/setup, names no Blazor script, without which nothing on it works.");
    }

    [Fact]
    public async Task An_unhealthy_panel_does_not_work()
    {
        using var client = Client(new Answering(path => path == "/health", HttpStatusCode.ServiceUnavailable));

        (await PanelVerification.CheckPagesAsync(client, Cancellation)).ShouldBe(["The panel is not healthy: its database does not answer."]);
    }

    [Fact]
    public async Task A_panel_whose_first_page_fails_does_not_work()
    {
        using var client = Client(new Answering(path => path == "/account/setup", HttpStatusCode.InternalServerError));

        (await PanelVerification.CheckPagesAsync(client, Cancellation)).ShouldBe(["The panel's first page answered 500, not a page."]);
    }

    [Fact]
    public async Task Docker_has_to_answer()
    {
        var runtime = new SimulatedContainerRuntime(new FakeTimeProvider());
        (await PanelVerification.CheckDockerAsync(runtime, Cancellation)).ShouldBeNull();

        runtime.BreakConnection();

        (await PanelVerification.CheckDockerAsync(runtime, Cancellation)).ShouldNotBeNull()
            .ShouldStartWith("The panel cannot list Docker's containers through the socket proxy: ");
    }

    /// <summary>Follows redirects, as the check's own client does.</summary>
    private HttpClient Client(params DelegatingHandler[] handlers) =>
        _panel.CreateDefaultClient([new RedirectHandler(), .. handlers]);

    /// <summary>Answers requests for some paths itself, as a broken panel would.</summary>
    private sealed class Answering(Func<string, bool> paths, HttpStatusCode status) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            paths(request.RequestUri!.AbsolutePath)
                ? Task.FromResult(new HttpResponseMessage(status) { RequestMessage = request })
                : base.SendAsync(request, cancellationToken);
    }

    /// <summary>Takes the scripts out of every page, as a host that does not add them would.</summary>
    private sealed class WithoutScripts : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (response.Content.Headers.ContentType?.MediaType != "text/html")
            {
                return response;
            }

            var html = await response.Content.ReadAsStringAsync(cancellationToken);
            var stripped = Regex.Replace(html, "<script[^>]*></script>", string.Empty);
            var content = new StringContent(stripped);
            content.Headers.ContentType = response.Content.Headers.ContentType;
            response.Content = content;
            return response;
        }
    }
}

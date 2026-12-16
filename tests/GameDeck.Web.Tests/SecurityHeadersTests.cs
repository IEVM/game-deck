using System.Net;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using GameDeck.Testing;
using GameDeck.Ui.Security;
using GameDeck.Web.Health;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GameDeck.Web.Tests;

public sealed class SecurityHeadersTests : IAsyncLifetime
{
    private static readonly HtmlParser _parser = new();

    private readonly PanelFactory _panel = new();
    private string _ownerKey = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // With an owner, as otherwise every page leads to setting one up.
    public async ValueTask InitializeAsync() => _ownerKey = await _panel.CreateOwnerAsync();

    public async ValueTask DisposeAsync() => await _panel.DisposeAsync();

    [Theory]
    [InlineData("/account/sign-in", HttpStatusCode.OK)]
    [InlineData("/", HttpStatusCode.Redirect)]
    public async Task Every_response_carries_the_headers(string path, HttpStatusCode status)
    {
        using var client = _panel.CreateClientWithoutRedirects();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Cancellation);

        response.StatusCode.ShouldBe(status);
        ShouldCarryTheHeaders(response);
    }

    [Fact]
    public async Task So_do_files_and_the_health_check()
    {
        using var client = _panel.CreateClientWithoutRedirects();
        var page = await ReadAsync(client, "/account/sign-in");
        var stylesheet = page.Document.QuerySelector("link[rel=stylesheet][href*=app]")!.GetAttribute("href")!;

        using var file = await client.GetAsync(new Uri(stylesheet, UriKind.Relative), Cancellation);
        using var health = await client.GetAsync(HealthProbe.Path, Cancellation);

        file.StatusCode.ShouldBe(HttpStatusCode.OK);
        ShouldCarryTheHeaders(file);
        health.StatusCode.ShouldBe(HttpStatusCode.OK);
        ShouldCarryTheHeaders(health);
    }

    [Fact]
    public async Task So_do_pages_for_those_signed_in_and_pages_that_are_not_there()
    {
        var browser = _panel.CreateBrowser();
        var signIn = await browser.OpenAsync("/account/sign-in", Cancellation);
        var code = await browser.SubmitAsync(signIn, "sign-in", new Dictionary<string, string>
        {
            ["Input.UserName"] = PanelFactory.OwnerName,
            ["Input.Password"] = PanelFactory.OwnerPassword,
        }, Cancellation);
        var signedIn = await browser.SubmitAsync(code, "sign-in-two-factor", new Dictionary<string, string>
        {
            ["Input.Code"] = Totp.Compute(_ownerKey, DateTimeOffset.UtcNow),
        }, Cancellation);
        signedIn.Path.ShouldBe("/");

        using var response = await browser.Client.GetAsync(new Uri("/activity", UriKind.Relative), Cancellation);

        response.RequestMessage!.RequestUri!.AbsolutePath.ShouldBe("/activity");
        ShouldCarryTheHeaders(response);

        // The page for a missing one is drawn anew, after the headers were cleared.
        using var missing = await browser.Client.GetAsync(new Uri("/does-not-exist", UriKind.Relative), Cancellation);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        ShouldCarryTheHeaders(missing);
    }

    [Fact]
    public async Task Even_a_response_that_was_cleared_carries_them()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        await using var app = builder.Build();
        app.UseSecurityHeaders();

        // As the error page does: it clears the response, headers included, and starts anew.
        app.Run(context =>
        {
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            return context.Response.WriteAsync("Something went wrong.", context.RequestAborted);
        });
        await app.StartAsync(Cancellation);
        using var client = app.GetTestClient();

        using var response = await client.GetAsync(new Uri("/", UriKind.Relative), Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        ShouldCarryTheHeaders(response);
    }

    [Fact]
    public async Task A_page_runs_only_the_panels_own_scripts_and_the_inline_one_it_allows()
    {
        using var client = _panel.CreateClientWithoutRedirects();

        var page = await ReadAsync(client, "/account/sign-in");

        var nonce = Directives(page.Policy)["script-src"][1]["'nonce-".Length..^1];
        var scripts = page.Document.QuerySelectorAll("script");
        scripts.ShouldNotBeEmpty();
        foreach (var script in scripts)
        {
            if (script.GetAttribute("src") is { } source)
            {
                new Uri(source, UriKind.RelativeOrAbsolute).IsAbsoluteUri.ShouldBeFalse(source);
            }
            else
            {
                script.GetAttribute("nonce").ShouldBe(nonce, script.OuterHtml);
            }
        }

        page.Document.QuerySelector("script[type=importmap]").ShouldNotBeNull().GetAttribute("nonce").ShouldBe(nonce);
    }

    [Fact]
    public async Task Each_response_has_a_nonce_of_its_own()
    {
        using var client = _panel.CreateClientWithoutRedirects();

        var first = await ReadAsync(client, "/account/sign-in");
        var second = await ReadAsync(client, "/account/sign-in");

        first.Policy.ShouldNotBe(second.Policy);
    }

    [Fact]
    public async Task Browsers_keep_to_HTTPS_once_they_have_seen_it()
    {
        using var https = _panel.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://deck.example.ts.net"), AllowAutoRedirect = false });
        using var http = _panel.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://deck.example.ts.net"), AllowAutoRedirect = false });

        using var secure = await https.GetAsync(new Uri("/account/sign-in", UriKind.Relative), Cancellation);
        using var plain = await http.GetAsync(new Uri("/account/sign-in", UriKind.Relative), Cancellation);

        secure.Headers.GetValues("Strict-Transport-Security").ShouldBe(["max-age=31536000"]);
        plain.Headers.Contains("Strict-Transport-Security").ShouldBeFalse();
    }

    [Fact]
    public void Responses_do_not_name_the_web_server() =>
        _panel.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.AddServerHeader.ShouldBeFalse();

    private static void ShouldCarryTheHeaders(HttpResponseMessage response)
    {
        var policy = Policy(response);
        policy["default-src"].ShouldBe(["'self'"]);
        policy["script-src"].Count.ShouldBe(2);
        policy["script-src"][0].ShouldBe("'self'");
        policy["script-src"][1].ShouldStartWith("'nonce-");
        policy["style-src"].ShouldBe(["'self'", "'unsafe-inline'"]);
        policy["img-src"].ShouldBe(["'self'", "data:"]);
        policy["connect-src"].ShouldBe(["'self'"]);
        policy["object-src"].ShouldBe(["'none'"]);
        policy["base-uri"].ShouldBe(["'self'"]);
        policy["form-action"].ShouldBe(["'self'"]);
        policy["frame-ancestors"].ShouldBe(["'none'"]);

        Header(response, "X-Frame-Options").ShouldBe("DENY");
        Header(response, "X-Content-Type-Options").ShouldBe("nosniff");
        Header(response, "Referrer-Policy").ShouldBe("no-referrer");
        Header(response, "Permissions-Policy").ShouldBe("camera=(), microphone=(), geolocation=(), payment=(), usb=()");
        Header(response, "Cross-Origin-Opener-Policy").ShouldBe("same-origin");
        Header(response, "Cross-Origin-Resource-Policy").ShouldBe("same-origin");
        Header(response, "Cross-Origin-Embedder-Policy").ShouldBe("require-corp");
    }

    // One policy, not Blazor's next to the panel's.
    private static Dictionary<string, List<string>> Policy(HttpResponseMessage response) =>
        Directives(Header(response, "Content-Security-Policy"));

    private static Dictionary<string, List<string>> Directives(string policy) =>
        policy.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(directive => directive.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToDictionary(parts => parts[0], parts => parts[1..].ToList());

    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.GetValues(name).ShouldHaveSingleItem(name);

    private static async Task<(string Policy, IHtmlDocument Document)> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Cancellation);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var document = await _parser.ParseDocumentAsync(await response.Content.ReadAsStringAsync(Cancellation), Cancellation);
        return (Header(response, "Content-Security-Policy"), document);
    }
}

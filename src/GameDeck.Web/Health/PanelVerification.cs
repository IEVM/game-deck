using System.Net;
using System.Text.RegularExpressions;
using GameDeck.Core.Containers;
using GameDeck.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GameDeck.Web.Health;

/// <summary>
/// Checks once that a panel that has just started works, which its health check does not
/// show: that it renders its first page, serves every script and style sheet that page
/// names, Blazor's script among them, and reaches Docker through the socket proxy. A
/// release that served no Blazor script was healthy, but no button on it worked.
/// install.sh runs this in the panel's container after starting a release, so an update
/// goes back to the release before if it fails. Like <see cref="HealthProbe"/>, it runs
/// the panel itself, with <see cref="Argument"/>.
/// </summary>
public static partial class PanelVerification
{
    public const string Argument = "--verify";

    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(15);

    /// <summary>Checks the panel on this machine; prints what is wrong and returns 1, or returns 0.</summary>
    public static async Task<int> RunAsync()
    {
        using var client = HealthProbe.CreateClient(_patience);
        using var patience = new CancellationTokenSource(_patience * 4);
        var problems = new List<string>(await CheckPagesAsync(client, patience.Token));

        // With the panel's own settings, so through the same proxy the panel uses.
        var builder = Host.CreateApplicationBuilder();
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddInfrastructure();
        using (var host = builder.Build())
        {
            if (await CheckDockerAsync(host.Services.GetRequiredService<IContainerRuntime>(), patience.Token) is { } problem)
            {
                problems.Add(problem);
            }
        }

        foreach (var problem in problems)
        {
            await Console.Error.WriteLineAsync(problem);
        }

        return problems.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// What is wrong with the pages of the panel the client talks to: its health, its first
    /// page and that page's scripts and style sheets. Empty if nothing is.
    /// </summary>
    public static async Task<IReadOnlyList<string>> CheckPagesAsync(HttpClient client, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        try
        {
            if (!await HealthProbe.IsHealthyAsync(client, cancellationToken))
            {
                return ["The panel is not healthy: its database does not answer."];
            }

            // Wherever the panel sends a visitor first: its setup or its sign-in page.
            using var page = await client.GetAsync(new Uri("/", UriKind.Relative), cancellationToken);
            if (page.StatusCode != HttpStatusCode.OK || page.Content.Headers.ContentType?.MediaType != "text/html")
            {
                return [$"The panel's first page answered {(int)page.StatusCode}, not a page."];
            }

            var html = await page.Content.ReadAsStringAsync(cancellationToken);
            var assets = Assets(html);
            var problems = new List<string>();
            if (!assets.Any(asset => asset.StartsWith("_framework/blazor.web.", StringComparison.Ordinal)))
            {
                problems.Add($"The panel's first page, {page.RequestMessage?.RequestUri?.AbsolutePath}, names no Blazor script, without which nothing on it works.");
            }

            foreach (var asset in assets)
            {
                // Relative to the pages' base, which is the root.
                using var response = await client.GetAsync(new Uri("/" + asset.TrimStart('/'), UriKind.Relative), cancellationToken);
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    problems.Add($"The panel does not serve {asset}, which its pages need: it answered {(int)response.StatusCode}.");
                }
            }

            return problems;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return [$"The panel does not answer: {exception.Message}"];
        }
    }

    /// <summary>What is wrong with reaching Docker, or null if nothing is.</summary>
    public static async Task<string?> CheckDockerAsync(IContainerRuntime runtime, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        try
        {
            await runtime.ListAsync(cancellationToken);
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || cancellationToken.IsCancellationRequested)
        {
            return $"The panel cannot list Docker's containers through the socket proxy: {exception.Message}";
        }
    }

    private static List<string> Assets(string html) =>
        [.. Scripts().Matches(html).Concat(StyleSheets().Matches(html))
            .Select(match => WebUtility.HtmlDecode(match.Groups["url"].Value))
            .Distinct(StringComparer.Ordinal)];

    [GeneratedRegex("""<script\b[^>]*\bsrc="(?<url>[^"]+)"[^>]*>""", RegexOptions.IgnoreCase)]
    private static partial Regex Scripts();

    [GeneratedRegex("""<link\b(?=[^>]*\brel="stylesheet")[^>]*\bhref="(?<url>[^"]+)"[^>]*>""", RegexOptions.IgnoreCase)]
    private static partial Regex StyleSheets();
}

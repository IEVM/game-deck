using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using GameDeck.Core;
using GameDeck.Core.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Infrastructure.Updates;

/// <summary>GameDeck's releases on GitHub, asked through its public API, without a token.</summary>
public sealed class GitHubReleaseFeed([FromKeyedServices(GitHubReleaseFeed.ClientKey)] HttpClient client) : IReleaseFeed
{
    /// <summary>The key of the HTTP client it uses.</summary>
    public const string ClientKey = "GitHub";

    /// <summary>The repository whose workflow the updater trusts; see updater.sh.</summary>
    public static readonly Uri Latest = new("https://api.github.com/repos/IEVM/game-deck/releases/latest");

    public async Task<Release> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Latest);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("GameDeck", PanelVersion.Current));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");

        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var latest = await response.Content.ReadFromJsonAsync<LatestRelease>(cancellationToken)
            ?? throw new InvalidDataException("GitHub answered with no release.");

        if (!ReleaseVersion.TryParse(latest.TagName, out var version))
        {
            throw new InvalidDataException($"The newest release on GitHub, '{latest.TagName}', is not numbered like a release.");
        }

        // Shown as a link, so only one to GitHub's own pages.
        if (latest.HtmlUrl is not { Scheme: "https", Host: "github.com" } page)
        {
            throw new InvalidDataException($"The newest release's page, '{latest.HtmlUrl}', is not on GitHub.");
        }

        return new Release(version, page, latest.PublishedAt);
    }

    private sealed record LatestRelease(
        [property: JsonPropertyName("tag_name")] string? TagName,
        [property: JsonPropertyName("html_url")] Uri? HtmlUrl,
        [property: JsonPropertyName("published_at")] DateTimeOffset PublishedAt);
}

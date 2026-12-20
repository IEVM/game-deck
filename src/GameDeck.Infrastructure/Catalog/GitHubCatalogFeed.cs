using System.Text;
using System.Text.Json.Serialization;
using GameDeck.Core.Catalog;
using GameDeck.Core.Updates;
using GameDeck.Infrastructure.GitHub;
using GameDeck.Infrastructure.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Infrastructure.Catalog;

/// <summary>The catalog's releases on GitHub, asked through its public API, without a token.</summary>
public sealed class GitHubCatalogFeed([FromKeyedServices(GitHubReleaseFeed.ClientKey)] HttpClient client) : ICatalogFeed
{
    /// <summary>The repository the catalog is published from.</summary>
    public const string Repository = "IEVM/game-deck-catalog";

    public static readonly Uri Latest = new($"https://api.github.com/repos/{Repository}/releases/latest");

    public async Task<CatalogRelease> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        using var request = GitHubRequests.Api(Latest);
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var latest = await response.Content.ReadFromJsonAsync<LatestRelease>(cancellationToken)
            ?? throw new InvalidDataException("GitHub answered with no release.");

        if (!ReleaseVersion.TryParse(latest.TagName, out var version))
        {
            throw new InvalidDataException($"The newest catalog release on GitHub, '{latest.TagName}', is not numbered like a release.");
        }

        // Shown as a link, so only one to the catalog's own pages.
        if (latest.HtmlUrl is not { Scheme: "https", Host: "github.com" } page
            || !page.AbsolutePath.StartsWith($"/{Repository}/", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"The newest catalog release's page, '{latest.HtmlUrl}', is not the catalog's on GitHub.");
        }

        var notes = latest.Body ?? "";
        return new CatalogRelease(version, page, latest.PublishedAt, notes.Length > CatalogRelease.MaxNotesLength ? notes[..CatalogRelease.MaxNotesLength] : notes);
    }

    public async Task<CatalogDownload> DownloadAsync(ReleaseVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        // The addresses are made here, from the version, not taken from GitHub's answer.
        var archive = await GitHubRequests.ReadAtMostAsync(client, Asset(version, CatalogArchive.FileName), CatalogArchive.MaxLength + 1, cancellationToken);
        var checksum = await GitHubRequests.ReadAtMostAsync(client, Asset(version, $"{CatalogArchive.FileName}.sha256"), CatalogArchive.MaxChecksumLength + 1, cancellationToken);
        return new CatalogDownload(archive, Encoding.UTF8.GetString(checksum));
    }

    /// <summary>Where a release's file is downloaded from.</summary>
    public static Uri Asset(ReleaseVersion version, string file) =>
        new($"https://github.com/{Repository}/releases/download/{version}/{file}");

    private sealed record LatestRelease(
        [property: JsonPropertyName("tag_name")] string? TagName,
        [property: JsonPropertyName("html_url")] Uri? HtmlUrl,
        [property: JsonPropertyName("published_at")] DateTimeOffset PublishedAt,
        [property: JsonPropertyName("body")] string? Body);
}

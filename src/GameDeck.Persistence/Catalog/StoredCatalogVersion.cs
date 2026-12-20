using GameDeck.Core.Catalog;
using GameDeck.Core.Updates;

namespace GameDeck.Persistence.Catalog;

/// <summary>A kept catalog version: the one in use or the one waiting, by its number.</summary>
internal sealed class StoredCatalogVersion
{
    private StoredCatalogVersion(string version, CatalogVersionState state, string page, DateTimeOffset publishedAt, string notes, DateTimeOffset downloadedAt)
    {
        Version = version;
        State = state;
        Page = page;
        PublishedAt = publishedAt;
        Notes = notes;
        DownloadedAt = downloadedAt;
    }

    public string Version { get; private set; }

    public CatalogVersionState State { get; set; }

    public string Page { get; private set; }

    public DateTimeOffset PublishedAt { get; private set; }

    public string Notes { get; private set; }

    public DateTimeOffset DownloadedAt { get; private set; }

    public List<StoredCatalogManifest> Manifests { get; private set; } = [];

    public static StoredCatalogVersion From(CatalogVersion version, CatalogVersionState state) =>
        new(version.Release.Version.ToString(), state, version.Release.Page.ToString(), version.Release.PublishedAt, version.Release.Notes, version.DownloadedAt)
        {
            Manifests = [.. version.Files.Select(file => new StoredCatalogManifest(version.Release.Version.ToString(), file.Name, file.Text))],
        };

    public CatalogVersion ToVersion()
    {
        if (!ReleaseVersion.TryParse(Version, out var number))
        {
            throw new InvalidDataException($"The kept catalog version '{Version}' is not numbered like a release.");
        }

        return new CatalogVersion(
            new CatalogRelease(number, new Uri(Page), PublishedAt, Notes),
            DownloadedAt,
            [.. Manifests.OrderBy(manifest => manifest.File, StringComparer.Ordinal).Select(manifest => new CatalogFile(manifest.File, manifest.Text))]);
    }
}

/// <summary>A manifest of a kept catalog version, as written.</summary>
internal sealed class StoredCatalogManifest(string version, string file, string text)
{
    public string Version { get; private set; } = version;

    public string File { get; private set; } = file;

    public string Text { get; private set; } = text;
}

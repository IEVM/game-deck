using System.Collections.Concurrent;
using GameDeck.Core.Catalog;
using GameDeck.Core.Updates;

namespace GameDeck.Simulation.Catalog;

/// <summary>
/// Catalog releases in memory. Without a release, it fails as if GitHub could not be
/// reached; so does downloading a version it has not published.
/// </summary>
public sealed class SimulatedCatalogFeed : ICatalogFeed
{
    private readonly ConcurrentDictionary<ReleaseVersion, CatalogDownload> _downloads = new();
    private volatile CatalogRelease? _latest;

    /// <summary>The release it gives as the newest; null to fail.</summary>
    public CatalogRelease? Latest => _latest;

    /// <summary>Publishes the version with those files, packed as the catalog's releases are, as the newest.</summary>
    public CatalogRelease Publish(string version, IEnumerable<CatalogFile> files, string notes = "")
    {
        ArgumentNullException.ThrowIfNull(files);
        return Publish(version, SampleCatalog.Pack(files), notes);
    }

    /// <summary>Publishes the version with that archive and checksum, as they are, as the newest.</summary>
    public CatalogRelease Publish(string version, CatalogDownload download, string notes = "")
    {
        ArgumentNullException.ThrowIfNull(download);
        if (!ReleaseVersion.TryParse(version, out var number))
        {
            throw new ArgumentException($"'{version}' is not numbered like a release.", nameof(version));
        }

        var release = new CatalogRelease(
            number,
            new Uri($"https://github.com/IEVM/game-deck-catalog/releases/tag/{number}"),
            new DateTimeOffset(number.Year, number.Month, number.Day, 9, 0, 0, TimeSpan.Zero),
            notes);
        _downloads[number] = download;
        _latest = release;
        return release;
    }

    /// <summary>Fails from now on as if GitHub could not be reached, until a version is published.</summary>
    public void Fail() => _latest = null;

    public Task<CatalogRelease> GetLatestAsync(CancellationToken cancellationToken = default) =>
        _latest is { } latest
            ? Task.FromResult(latest)
            : Task.FromException<CatalogRelease>(new HttpRequestException("The simulated catalog feed has no release."));

    public Task<CatalogDownload> DownloadAsync(ReleaseVersion version, CancellationToken cancellationToken = default) =>
        _downloads.TryGetValue(version, out var download)
            ? Task.FromResult(download)
            : Task.FromException<CatalogDownload>(new HttpRequestException($"The simulated catalog feed has no version {version}."));
}

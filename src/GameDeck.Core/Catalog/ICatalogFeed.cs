using GameDeck.Core.Updates;

namespace GameDeck.Core.Catalog;

/// <summary>Where the catalog's versions are published: its releases on GitHub, or releases in memory in the playground.</summary>
public interface ICatalogFeed
{
    /// <summary>The newest version; throws if it cannot be asked for, or the answer is not a catalog version.</summary>
    Task<CatalogRelease> GetLatestAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// That version's archive and checksum, unchecked. Either may be cut short just past
    /// the longest <see cref="CatalogArchive"/> takes, which it then refuses.
    /// </summary>
    Task<CatalogDownload> DownloadAsync(ReleaseVersion version, CancellationToken cancellationToken = default);
}

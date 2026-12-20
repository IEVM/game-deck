using GameDeck.Core.Updates;

namespace GameDeck.Core.Catalog;

/// <summary>
/// The catalog versions the panel keeps: the one in use, whose games the panel knows, and
/// the newest one downloaded, which waits for the owner to agree to it. Both are kept whole.
/// </summary>
public interface ICatalogStore
{
    /// <summary>The version in that state, with its manifests; null if there is none.</summary>
    Task<CatalogVersion?> FindAsync(CatalogVersionState state, CancellationToken cancellationToken = default);

    /// <summary>Keeps the version as the one that waits, in place of any that waited before.</summary>
    Task KeepWaitingAsync(CatalogVersion version, CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts the version that waits, if it is that one, in use, in place of the one in use,
    /// which goes; false if no version or another one waits.
    /// </summary>
    Task<bool> UseWaitingAsync(ReleaseVersion version, CancellationToken cancellationToken = default);
}

/// <summary>Whether a kept version is in use or waits for the owner.</summary>
public enum CatalogVersionState
{
    InUse,
    Waiting,
}

/// <summary>A catalog version as kept: its release, when it was downloaded, and its manifests.</summary>
public sealed record CatalogVersion(CatalogRelease Release, DateTimeOffset DownloadedAt, IReadOnlyList<CatalogFile> Files);

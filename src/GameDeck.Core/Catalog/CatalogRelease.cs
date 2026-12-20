using GameDeck.Core.Updates;

namespace GameDeck.Core.Catalog;

/// <summary>
/// A published version of the catalog: its number, numbered as GameDeck's own releases are,
/// the page that lists its changes, when it came out, and its release notes.
/// </summary>
public sealed record CatalogRelease(ReleaseVersion Version, Uri Page, DateTimeOffset PublishedAt, string Notes)
{
    /// <summary>The longest release notes kept; longer ones are cut short.</summary>
    public const int MaxNotesLength = 16 * 1024;
}

/// <summary>A catalog version's files as downloaded: the archive of its manifests, and the checksum file next to it.</summary>
public sealed record CatalogDownload(byte[] Archive, string Checksum);

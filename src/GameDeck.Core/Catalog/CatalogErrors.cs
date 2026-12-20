namespace GameDeck.Core.Catalog;

public static class CatalogErrors
{
    /// <summary>The code of <see cref="Invalid"/> and <see cref="TooLong"/>, whatever was wrong.</summary>
    public const string InvalidCode = "catalog.invalid-manifest";

    /// <summary>What is wrong with a manifest, each problem a sentence.</summary>
    public static Error Invalid(IEnumerable<string> problems) => new(InvalidCode, string.Join(" ", problems));

    public static Error TooLong { get; } = new(
        InvalidCode,
        $"It is longer than {GameManifestReader.MaxLength / 1024} KiB, more than any manifest needs.");

    public static Error Twice(string id, string first) => new(
        "catalog.twice",
        $"It is for {id}, which the manifest of {first} is for already.");

    public static Error ChecksumUnreadable { get; } = new(
        "catalog.checksum-unreadable",
        $"The version's checksum file does not give the checksum of {CatalogArchive.FileName}.");

    public static Error ChecksumDiffers { get; } = new(
        "catalog.checksum-differs",
        $"The version's {CatalogArchive.FileName} is not the one its checksum is for. Try again later.");

    public static Error ArchiveTooLarge { get; } = new(
        "catalog.archive-too-large",
        $"The version's {CatalogArchive.FileName} is larger than {CatalogArchive.MaxLength / 1024 / 1024} MiB, more than any catalog needs.");

    public static Error ArchiveUnreadable { get; } = new(
        "catalog.archive-unreadable",
        $"The version's {CatalogArchive.FileName} is not a gzipped tar of manifests.");

    public static Error NoManifests { get; } = new(
        "catalog.no-manifests",
        "The version holds no manifests.");

    public static Error TooManyManifests { get; } = new(
        "catalog.too-many-manifests",
        $"The version holds more than {CatalogArchive.MaxManifests} manifests.");

    public static Error NotAManifest(string entry) => new(
        "catalog.not-a-manifest",
        $"The version holds {entry}, which is not a manifest named for its game, such as minecraft.yaml.");

    public static Error ManifestTooLong(string file) => new(
        InvalidCode,
        $"{file} is longer than {GameManifestReader.MaxLength / 1024} KiB, more than any manifest needs.");

    public static Error ManifestTwice(string file) => new(
        "catalog.manifest-twice",
        $"The version holds {file} twice.");

    /// <summary>A manifest of a version that the panel cannot read, so it does not offer the version.</summary>
    public static Error Unreadable(string file, Error error) => new(
        error.Code,
        $"{file}: {error.Message}");

    public static Error Misnamed(string file, string id) => new(
        "catalog.misnamed",
        $"{file} is for {id}, so it would be named {id}.yaml.");

    public static Error FeedUnreachable { get; } = new(
        "catalog.feed-unreachable",
        "GitHub could not be asked for the newest catalog. Try again later.");

    public static Error NotWaiting(string version) => new(
        "catalog.not-waiting",
        $"Catalog version {version} is not the one waiting to be used. Reload the page.");

    public static Error OwnerOnly { get; } = new(
        "catalog.owner-only",
        "Only the owner can change the catalog.");

    public static Error Newer(int schema) => new(
        "catalog.newer-schema",
        $"It is written for version {schema} of the manifest schema, and this GameDeck reads up to version {GameManifest.SchemaVersion}. A newer GameDeck reads it.");
}

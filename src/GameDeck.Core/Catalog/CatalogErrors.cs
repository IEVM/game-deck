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

    public static Error Newer(int schema) => new(
        "catalog.newer-schema",
        $"It is written for version {schema} of the manifest schema, and this GameDeck reads up to version {GameManifest.SchemaVersion}. A newer GameDeck reads it.");
}

namespace GameDeck.Infrastructure.Catalog;

/// <summary>Where the catalog is; the <c>Catalog</c> section of the settings.</summary>
public sealed class CatalogOptions
{
    public const string Section = "Catalog";

    /// <summary>The folder with the manifests, as full path. Unset, the panel knows no games.</summary>
    public string? Directory { get; set; }
}

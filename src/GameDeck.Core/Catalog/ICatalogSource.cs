namespace GameDeck.Core.Catalog;

/// <summary>Where the catalog's manifests come from: a folder on the host, or samples in the playground.</summary>
public interface ICatalogSource
{
    /// <summary>
    /// The manifests, each by its file name. A file longer than
    /// <see cref="GameManifestReader.MaxLength"/> may be cut short just past it, which the
    /// reader refuses.
    /// </summary>
    Task<IReadOnlyList<CatalogFile>> ListAsync(CancellationToken cancellationToken = default);
}

/// <summary>A manifest as written, such as minecraft.yaml.</summary>
public sealed record CatalogFile(string Name, string Text);

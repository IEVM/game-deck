using GameDeck.Core.Catalog;

namespace GameDeck.Infrastructure.Catalog;

/// <summary>
/// The manifests in a folder: its .yaml and .yml files, not those in folders inside it. What
/// <c>--check-catalog</c> reads; the panel's own catalog is the version in use.
/// </summary>
public sealed class FolderCatalogSource(string directory) : ICatalogSource
{
    public async Task<IReadOnlyList<CatalogFile>> ListAsync(CancellationToken cancellationToken = default)
    {
        var files = new List<CatalogFile>();
        foreach (var path in Directory.EnumerateFiles(directory).Where(IsManifest))
        {
            files.Add(new CatalogFile(Path.GetFileName(path), await ReadAsync(path, cancellationToken)));
        }

        return files;
    }

    private static bool IsManifest(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".yaml" or ".yml";

    // No more than one character past the longest a manifest may be, which the reader then
    // refuses, so a huge file is not read whole.
    private static async Task<string> ReadAsync(string path, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(path);
        var buffer = new char[GameManifestReader.MaxLength + 1];
        var read = 0;
        while (read < buffer.Length && await reader.ReadAsync(buffer.AsMemory(read), cancellationToken) is var count and > 0)
        {
            read += count;
        }

        return new string(buffer, 0, read);
    }
}

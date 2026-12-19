using GameDeck.Core.Catalog;
using Microsoft.Extensions.Options;

namespace GameDeck.Infrastructure.Catalog;

/// <summary>The manifests in the catalog's folder: its .yaml and .yml files, not those in folders inside it.</summary>
public sealed class FolderCatalogSource(IOptions<CatalogOptions> options) : ICatalogSource
{
    public async Task<IReadOnlyList<CatalogFile>> ListAsync(CancellationToken cancellationToken = default)
    {
        if (options.Value.Directory is not { } directory)
        {
            return [];
        }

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

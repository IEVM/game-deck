using System.Reflection;
using GameDeck.Core.Catalog;

namespace GameDeck.Simulation.Catalog;

/// <summary>
/// A catalog in memory, which starts with the samples in this folder: Minecraft and
/// Enshrouded. Tests and the playground may put other manifests into it.
/// </summary>
public sealed class SimulatedCatalogSource : ICatalogSource
{
    private const string Prefix = "Catalog/";

    private readonly Lock _lock = new();
    private readonly Dictionary<string, string> _files = Samples().ToDictionary(file => file.Name, file => file.Text, StringComparer.Ordinal);

    public Task<IReadOnlyList<CatalogFile>> ListAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<CatalogFile>>([.. _files.Select(file => new CatalogFile(file.Key, file.Value))]);
        }
    }

    /// <summary>Adds the file, or replaces the one with its name.</summary>
    public void Put(CatalogFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        lock (_lock)
        {
            _files[file.Name] = file.Text;
        }
    }

    /// <summary>The sample manifests, as they are written.</summary>
    public static IReadOnlyList<CatalogFile> Samples()
    {
        var assembly = typeof(SimulatedCatalogSource).Assembly;
        return [.. assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(name => new CatalogFile(name[Prefix.Length..], Read(assembly, name)))];
    }

    private static string Read(Assembly assembly, string name)
    {
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }
}

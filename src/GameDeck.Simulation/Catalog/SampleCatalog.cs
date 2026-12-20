using System.Formats.Tar;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using GameDeck.Core.Catalog;

namespace GameDeck.Simulation.Catalog;

/// <summary>The sample manifests in this folder, Minecraft and Enshrouded, and catalog archives made as the catalog's releases make them.</summary>
public static class SampleCatalog
{
    private const string Prefix = "Catalog/";

    /// <summary>The sample manifests, as they are written.</summary>
    public static IReadOnlyList<CatalogFile> Manifests()
    {
        var assembly = typeof(SampleCatalog).Assembly;
        return [.. assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(name => new CatalogFile(name[Prefix.Length..], Read(assembly, name)))];
    }

    /// <summary>
    /// The manifests as a release publishes them: a gzipped tar of the files, with no folder,
    /// and its checksum as sha256sum writes it.
    /// </summary>
    public static CatalogDownload Pack(IEnumerable<CatalogFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        using var archive = new MemoryStream();
        using (var gzip = new GZipStream(archive, CompressionLevel.SmallestSize, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Ustar))
        {
            foreach (var file in files.OrderBy(file => file.Name, StringComparer.Ordinal))
            {
                tar.WriteEntry(new UstarTarEntry(TarEntryType.RegularFile, file.Name)
                {
                    DataStream = new MemoryStream(Encoding.UTF8.GetBytes(file.Text)),
                    ModificationTime = DateTimeOffset.UnixEpoch,
                    Mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead,
                });
            }
        }

        var bytes = archive.ToArray();
        return new CatalogDownload(bytes, $"{Convert.ToHexStringLower(SHA256.HashData(bytes))}  {CatalogArchive.FileName}\n");
    }

    private static string Read(Assembly assembly, string name)
    {
        using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }
}

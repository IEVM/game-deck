using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace GameDeck.Core.Catalog;

/// <summary>
/// Opens a catalog version as its release publishes it: <c>catalog.tar.gz</c>, a gzipped tar
/// of the manifests themselves, and <c>catalog.tar.gz.sha256</c>, its checksum as
/// <c>sha256sum</c> writes it. It takes nothing it does not expect: an archive whose
/// checksum differs, that is larger than any catalog needs, or that holds anything but
/// manifest files named for a game, such as a folder, a link or a path, is refused whole.
/// </summary>
public static partial class CatalogArchive
{
    /// <summary>The largest archive taken: many times what a catalog of every game needs.</summary>
    public const int MaxLength = 1024 * 1024;

    /// <summary>The longest checksum file taken; the right one is 81 characters.</summary>
    public const int MaxChecksumLength = 1024;

    /// <summary>The most manifests a catalog holds.</summary>
    public const int MaxManifests = 200;

    /// <summary>The file the archive is published as, which the checksum file names.</summary>
    public const string FileName = "catalog.tar.gz";

    private static readonly UTF8Encoding _strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The manifests in the archive, by file name, once the archive has proved to be the one published.</summary>
    public static Result<IReadOnlyList<CatalogFile>> Open(CatalogDownload download)
    {
        ArgumentNullException.ThrowIfNull(download);

        if (Checksum().Match(download.Checksum) is not { Success: true } checksum)
        {
            return CatalogErrors.ChecksumUnreadable;
        }

        if (download.Archive.Length > MaxLength)
        {
            return CatalogErrors.ArchiveTooLarge;
        }

        if (!Convert.ToHexStringLower(SHA256.HashData(download.Archive)).Equals(checksum.Groups[1].Value, StringComparison.Ordinal))
        {
            return CatalogErrors.ChecksumDiffers;
        }

        try
        {
            return Read(download.Archive);
        }
        catch (Exception exception) when (exception is InvalidDataException or FormatException or EndOfStreamException or DecoderFallbackException)
        {
            return CatalogErrors.ArchiveUnreadable;
        }
    }

    private static Result<IReadOnlyList<CatalogFile>> Read(byte[] archive)
    {
        using var gzip = new GZipStream(new MemoryStream(archive, writable: false), CompressionMode.Decompress);
        using var tar = new TarReader(gzip);
        var files = new List<CatalogFile>();
        while (tar.GetNextEntry() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || !ManifestName().IsMatch(entry.Name))
            {
                return CatalogErrors.NotAManifest(entry.Name);
            }

            if (files.Count == MaxManifests)
            {
                return CatalogErrors.TooManyManifests;
            }

            if (entry.Length > GameManifestReader.MaxLength || entry.DataStream is not { } data)
            {
                return CatalogErrors.ManifestTooLong(entry.Name);
            }

            if (files.Exists(file => file.Name == entry.Name))
            {
                return CatalogErrors.ManifestTwice(entry.Name);
            }

            using var text = new StreamReader(data, _strictUtf8);
            files.Add(new CatalogFile(entry.Name, text.ReadToEnd()));
        }

        return files.Count == 0 ? CatalogErrors.NoManifests : files;
    }

    // As sha256sum writes it: the hash, two spaces, the file's name, and a line break.
    [GeneratedRegex("^([0-9a-f]{64})  catalog\\.tar\\.gz\\n?\\z")]
    private static partial Regex Checksum();

    // What a game's id may be made of, and .yaml, with no folder. Each manifest is checked
    // to be for the game its file is named for once it has been read.
    [GeneratedRegex("^[a-z0-9-]{1,40}\\.yaml\\z")]
    private static partial Regex ManifestName();
}

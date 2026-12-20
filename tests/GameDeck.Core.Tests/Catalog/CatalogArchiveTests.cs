using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using GameDeck.Core.Catalog;
using GameDeck.Simulation.Catalog;

namespace GameDeck.Core.Tests.Catalog;

public sealed class CatalogArchiveTests
{
    [Fact]
    public void Opens_the_manifests_of_an_archive_as_the_catalogs_releases_pack_them()
    {
        var files = CatalogArchive.Open(SampleCatalog.Pack(SampleCatalog.Manifests())).Value;

        files.ShouldBe(SampleCatalog.Manifests(), ignoreOrder: true);
    }

    [Fact]
    public void Takes_the_checksum_as_sha256sum_writes_it_with_or_without_the_line_break()
    {
        var download = SampleCatalog.Pack(SampleCatalog.Manifests());

        CatalogArchive.Open(download with { Checksum = download.Checksum.TrimEnd('\n') }).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a checksum")]
    [InlineData("{0} catalog.tar.gz\n")]
    [InlineData("{0}  other.tar.gz\n")]
    [InlineData("{0}  catalog.tar.gz\n\n")]
    public void Refuses_a_checksum_file_that_does_not_give_the_archives_checksum(string checksum)
    {
        var download = SampleCatalog.Pack(SampleCatalog.Manifests());
        var hash = download.Checksum[..64];

        CatalogArchive.Open(download with { Checksum = string.Format(null, checksum, hash) }).Error
            .ShouldBe(CatalogErrors.ChecksumUnreadable);
    }

    [Fact]
    public void Takes_the_checksum_in_lower_case_only_as_sha256sum_writes_it()
    {
        var download = SampleCatalog.Pack(SampleCatalog.Manifests());

        CatalogArchive.Open(download with { Checksum = download.Checksum.ToUpperInvariant() }).Error
            .ShouldBe(CatalogErrors.ChecksumUnreadable);
    }

    [Fact]
    public void Refuses_an_archive_that_is_not_the_one_its_checksum_is_for()
    {
        var download = SampleCatalog.Pack(SampleCatalog.Manifests());
        var other = SampleCatalog.Pack(SampleCatalog.Manifests().Take(1));

        CatalogArchive.Open(download with { Archive = other.Archive }).Error.ShouldBe(CatalogErrors.ChecksumDiffers);
    }

    [Fact]
    public void Refuses_an_archive_larger_than_any_catalog_needs() =>
        CatalogArchive.Open(Signed(new byte[CatalogArchive.MaxLength + 1])).Error.ShouldBe(CatalogErrors.ArchiveTooLarge);

    [Fact]
    public void Refuses_what_is_not_a_gzipped_tar() =>
        CatalogArchive.Open(Signed(Encoding.UTF8.GetBytes("schema: 1\n"))).Error.ShouldBe(CatalogErrors.ArchiveUnreadable);

    [Theory]
    [InlineData("games/minecraft.yaml")]
    [InlineData("../minecraft.yaml")]
    [InlineData("/minecraft.yaml")]
    [InlineData("minecraft.yml")]
    [InlineData("Minecraft.yaml")]
    [InlineData("README.md")]
    public void Refuses_an_archive_with_a_file_that_is_not_a_manifest_named_for_a_game(string name) =>
        CatalogArchive.Open(Packed(Regular(name, "schema: 1\n"))).Error.ShouldBe(CatalogErrors.NotAManifest(name));

    [Theory]
    [InlineData(TarEntryType.Directory)]
    [InlineData(TarEntryType.SymbolicLink)]
    [InlineData(TarEntryType.HardLink)]
    public void Refuses_an_archive_with_anything_but_files(TarEntryType type)
    {
        var entry = new UstarTarEntry(type, "minecraft.yaml");
        if (type is not TarEntryType.Directory)
        {
            entry.LinkName = "/etc/passwd";
        }

        CatalogArchive.Open(Packed(entry)).Error.ShouldBe(CatalogErrors.NotAManifest("minecraft.yaml"));
    }

    [Fact]
    public void Refuses_a_manifest_longer_than_any_manifest_needs() =>
        CatalogArchive.Open(Packed(Regular("minecraft.yaml", new string('#', GameManifestReader.MaxLength + 1)))).Error
            .ShouldBe(CatalogErrors.ManifestTooLong("minecraft.yaml"));

    [Fact]
    public void Refuses_a_manifest_that_is_not_UTF8() =>
        CatalogArchive.Open(Packed(Regular("minecraft.yaml", [0x6e, 0x61, 0x6d, 0x65, 0x3a, 0x20, 0xff, 0xfe]))).Error
            .ShouldBe(CatalogErrors.ArchiveUnreadable);

    [Fact]
    public void Refuses_a_manifest_held_twice() =>
        CatalogArchive.Open(Packed(Regular("minecraft.yaml", "a"), Regular("minecraft.yaml", "b"))).Error
            .ShouldBe(CatalogErrors.ManifestTwice("minecraft.yaml"));

    [Fact]
    public void Refuses_more_manifests_than_a_catalog_holds()
    {
        var entries = Enumerable.Range(0, CatalogArchive.MaxManifests + 1).Select(number => Regular($"game-{number}.yaml", "schema: 1\n"));

        CatalogArchive.Open(Packed([.. entries])).Error.ShouldBe(CatalogErrors.TooManyManifests);
    }

    [Fact]
    public void Refuses_an_archive_without_files()
    {
        // A tar of nothing: the two empty blocks that end every tar.
        using var archive = new MemoryStream();
        using (var gzip = new GZipStream(archive, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(new byte[1024]);
        }

        CatalogArchive.Open(Signed(archive.ToArray())).Error.ShouldBe(CatalogErrors.NoManifests);
    }

    private static UstarTarEntry Regular(string name, string text) => Regular(name, Encoding.UTF8.GetBytes(text));

    private static UstarTarEntry Regular(string name, byte[] bytes) =>
        new(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(bytes) };

    private static CatalogDownload Packed(params TarEntry[] entries)
    {
        using var archive = new MemoryStream();
        using (var gzip = new GZipStream(archive, CompressionLevel.Fastest, leaveOpen: true))
        using (var tar = new TarWriter(gzip, TarEntryFormat.Ustar))
        {
            foreach (var entry in entries)
            {
                tar.WriteEntry(entry);
            }
        }

        return Signed(archive.ToArray());
    }

    private static CatalogDownload Signed(byte[] archive) =>
        new(archive, $"{Convert.ToHexStringLower(SHA256.HashData(archive))}  catalog.tar.gz\n");
}

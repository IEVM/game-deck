using GameDeck.Core.Catalog;
using GameDeck.Infrastructure.Catalog;
using Microsoft.Extensions.Options;

namespace GameDeck.Infrastructure.Tests.Catalog;

public sealed class FolderCatalogSourceTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("gamedeck-catalog-tests-");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task Without_a_folder_there_are_no_manifests() =>
        (await new FolderCatalogSource(Options.Create(new CatalogOptions())).ListAsync(Cancellation)).ShouldBeEmpty();

    [Fact]
    public async Task Lists_the_YAML_files_in_the_folder_itself()
    {
        await WriteAsync("minecraft.yaml", "id: minecraft\n");
        await WriteAsync("Enshrouded.YML", "id: enshrouded\n");
        await WriteAsync("README.md", "# The catalog\n");
        _folder.CreateSubdirectory("drafts");
        await WriteAsync("drafts/valheim.yaml", "id: valheim\n");

        var files = await Source().ListAsync(Cancellation);

        files.ShouldBe(
            [new CatalogFile("Enshrouded.YML", "id: enshrouded\n"), new CatalogFile("minecraft.yaml", "id: minecraft\n")],
            ignoreOrder: true);
    }

    [Fact]
    public async Task Reads_no_further_than_one_character_past_the_longest_manifest()
    {
        await WriteAsync("huge.yaml", new string('#', 3 * GameManifestReader.MaxLength));

        var file = (await Source().ListAsync(Cancellation)).ShouldHaveSingleItem();

        file.Text.Length.ShouldBe(GameManifestReader.MaxLength + 1);
        GameManifestReader.Read(file.Text).Error.ShouldBe(CatalogErrors.TooLong);
    }

    private FolderCatalogSource Source() =>
        new(Options.Create(new CatalogOptions { Directory = _folder.FullName }));

    private Task WriteAsync(string name, string text) =>
        File.WriteAllTextAsync(Path.Combine(_folder.FullName, name), text, Cancellation);
}

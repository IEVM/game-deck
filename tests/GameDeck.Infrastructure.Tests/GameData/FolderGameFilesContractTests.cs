using GameDeck.Core.GameData;
using GameDeck.Infrastructure.GameData;
using GameDeck.Testing;
using Microsoft.Extensions.Options;

namespace GameDeck.Infrastructure.Tests.GameData;

/// <summary>Against a folder of its own, as the game data folder mounted into the panel.</summary>
public sealed class FolderGameFilesContractTests : GameFilesContract, IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("gamedeck-game-data-tests-");
    private readonly DirectoryInfo _outside = Directory.CreateTempSubdirectory("gamedeck-outside-tests-");

    public FolderGameFilesContractTests() =>
        Files = new FolderGameFiles(Options.Create(new GameDataOptions { Directory = _root.FullName }));

    protected override IGameFiles Files { get; }

    public void Dispose()
    {
        _root.Delete(recursive: true);
        _outside.Delete(recursive: true);
    }

    protected override void CreateFolder(string path) => Directory.CreateDirectory(Path.Combine(_root.FullName, path));

    protected override void CreateFile(string path)
    {
        var file = new FileInfo(Path.Combine(_root.FullName, path));
        file.Directory!.Create();
        file.Create().Dispose();
    }

    [Fact]
    public async Task Without_a_folder_set_there_is_no_game_data_folder()
    {
        var files = new FolderGameFiles(Options.Create(new GameDataOptions()));

        files.IsAvailable.ShouldBeFalse();
        (await files.ListFoldersAsync(2, Cancellation)).ShouldBeEmpty();
        (await files.FolderExistsAsync("minecraft", Cancellation)).ShouldBeFalse();
    }

    [Fact]
    public async Task Does_not_follow_links_which_could_lead_out()
    {
        Directory.CreateDirectory(Path.Combine(_outside.FullName, "world"));
        File.Create(Path.Combine(_outside.FullName, "world", "level.dat")).Dispose();
        CreateFolder("minecraft/data/world");
        Directory.CreateSymbolicLink(Path.Combine(_root.FullName, "elsewhere"), _outside.FullName);
        File.CreateSymbolicLink(Path.Combine(_root.FullName, "minecraft/data/world/level.dat"), Path.Combine(_outside.FullName, "world", "level.dat"));

        (await Files.ListFoldersAsync(2, Cancellation)).ShouldBe(["minecraft", "minecraft/data"]);
        (await Files.FolderExistsAsync("elsewhere/world", Cancellation)).ShouldBeFalse();
        (await Files.HasFileAsync("elsewhere/world", "level.dat", Cancellation)).ShouldBeFalse();
        (await Files.HasFileAsync("minecraft/data/world", "level.dat", Cancellation)).ShouldBeFalse();
    }
}

using GameDeck.Core.GameData;
using Shouldly;
using Xunit;

namespace GameDeck.Testing;

/// <summary>
/// What every <see cref="IGameFiles"/> must do, run against the game data folder on disk
/// and against the simulated one. A test class inherits this and says how to put folders
/// and files into a game data folder of its own, which starts empty.
/// </summary>
public abstract class GameFilesContract
{
    protected static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    protected abstract IGameFiles Files { get; }

    /// <summary>Puts the folder there, and the folders it is in.</summary>
    protected abstract void CreateFolder(string path);

    /// <summary>Puts an empty file there, and the folders it is in.</summary>
    protected abstract void CreateFile(string path);

    [Fact]
    public async Task Lists_the_folders_down_to_the_depth_asked_in_order_without_hidden_ones()
    {
        CreateFile("minecraft/data/world/level.dat");
        CreateFolder("enshrouded/data");
        CreateFolder("enshrouded/.cache");
        CreateFolder(".trash/old");
        CreateFile("notes.txt");

        Files.IsAvailable.ShouldBeTrue();
        (await Files.ListFoldersAsync(2, Cancellation)).ShouldBe(["enshrouded", "enshrouded/data", "minecraft", "minecraft/data"]);
        (await Files.ListFoldersAsync(1, Cancellation)).ShouldBe(["enshrouded", "minecraft"]);
    }

    [Fact]
    public async Task Knows_which_folders_are_there()
    {
        CreateFile("minecraft/data/world/level.dat");

        (await Files.FolderExistsAsync("minecraft/data/world", Cancellation)).ShouldBeTrue();
        (await Files.FolderExistsAsync("minecraft/data/nether", Cancellation)).ShouldBeFalse();
        (await Files.FolderExistsAsync("minecraft/data/world/level.dat", Cancellation)).ShouldBeFalse();
        (await Files.FolderExistsAsync("Minecraft/data", Cancellation)).ShouldBeFalse();
    }

    [Fact]
    public async Task Finds_a_file_by_its_pattern_in_the_folder_itself()
    {
        CreateFile("enshrouded/data/savegame/3ad85aea.ksd");
        CreateFile("enshrouded/data/savegame/backup/3ad85aea-1.ksd");
        CreateFile("minecraft/data/world/level.dat");

        (await Files.HasFileAsync("enshrouded/data/savegame", "*.ksd", Cancellation)).ShouldBeTrue();
        (await Files.HasFileAsync("enshrouded/data/savegame", "3ad85ae?.ksd", Cancellation)).ShouldBeTrue();
        (await Files.HasFileAsync("enshrouded/data/savegame", "*.KSD", Cancellation)).ShouldBeFalse();
        (await Files.HasFileAsync("enshrouded/data", "*.ksd", Cancellation)).ShouldBeFalse();
        (await Files.HasFileAsync("minecraft/data/world", "level.dat", Cancellation)).ShouldBeTrue();
        (await Files.HasFileAsync("minecraft/data/nether", "level.dat", Cancellation)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../minecraft")]
    [InlineData("minecraft/../minecraft")]
    [InlineData("/minecraft")]
    [InlineData("minecraft/")]
    public async Task Never_leaves_the_game_data_folder(string path)
    {
        CreateFile("minecraft/level.dat");

        (await Files.FolderExistsAsync(path, Cancellation)).ShouldBeFalse();
        (await Files.HasFileAsync(path, "level.dat", Cancellation)).ShouldBeFalse();
    }
}

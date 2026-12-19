using GameDeck.Core.GameData;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;

namespace GameDeck.Simulation.Tests.GameData;

public sealed class SimulatedGameFilesContractTests : GameFilesContract
{
    private readonly SimulatedGameFiles _files = new();

    protected override IGameFiles Files => _files;

    protected override void CreateFolder(string path) => _files.AddFolder(path);

    protected override void CreateFile(string path) => _files.AddFile(path);

    [Fact]
    public async Task Without_a_game_data_folder_nothing_is_there()
    {
        _files.AddFile("minecraft/data/world/level.dat");
        _files.IsAvailable = false;

        (await _files.ListFoldersAsync(2, Cancellation)).ShouldBeEmpty();
        (await _files.FolderExistsAsync("minecraft/data", Cancellation)).ShouldBeFalse();
        (await _files.HasFileAsync("minecraft/data/world", "level.dat", Cancellation)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_folder_taken_away_takes_what_is_in_it()
    {
        _files.AddFile("minecraft/data/world/level.dat");
        _files.AddFolder("minecraft/database");

        _files.Remove("minecraft/data");

        (await _files.ListFoldersAsync(3, Cancellation)).ShouldBe(["minecraft", "minecraft/database"]);
        (await _files.HasFileAsync("minecraft/data/world", "level.dat", Cancellation)).ShouldBeFalse();
    }
}

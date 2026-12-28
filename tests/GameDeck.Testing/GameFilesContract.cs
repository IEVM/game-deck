using GameDeck.Core;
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

    /// <summary>Puts a file of that many bytes there, and the folders it is in.</summary>
    protected abstract void CreateFile(string path, int size = 0);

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

    [Fact]
    public async Task Lists_the_folders_in_a_folder_whose_names_match()
    {
        CreateFile("minecraft/data/world/level.dat");
        CreateFolder("minecraft/data/world.backup-20261221-093000");
        CreateFolder("minecraft/data/world.backup-20261220-093000/region");
        CreateFolder("minecraft/data/worldly");
        CreateFile("minecraft/data/world.backup-notes");

        (await Files.ListFoldersInAsync("minecraft/data", "world.backup-*", Cancellation))
            .ShouldBe(["world.backup-20261220-093000", "world.backup-20261221-093000"]);
        (await Files.ListFoldersInAsync("", "mine*", Cancellation)).ShouldBe(["minecraft"]);
        (await Files.ListFoldersInAsync("minecraft/nether", "*", Cancellation)).ShouldBeEmpty();
        (await Files.ListFoldersInAsync("..", "*", Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Measures_the_files_in_a_folder_and_in_the_folders_in_it()
    {
        CreateFile("minecraft/data/world/level.dat", 3);
        CreateFile("minecraft/data/world/region/r.0.0.mca", 5);
        CreateFile("minecraft/data/server.properties", 7);

        (await Files.MeasureAsync("minecraft/data/world", Cancellation)).ShouldBe(8);
        (await Files.MeasureAsync("minecraft/data/nether", Cancellation)).ShouldBe(0);
        (await Files.FreeSpaceAsync(Cancellation)).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Copies_a_folder_with_everything_in_it_and_leaves_it_as_it_was()
    {
        CreateFile("minecraft/data/world/level.dat", 3);
        CreateFile("minecraft/data/world/region/r.0.0.mca", 5);
        CreateFolder("minecraft/data/world/empty");

        (await Files.CopyFolderAsync("minecraft/data/world", "minecraft/data/world.copy", Cancellation)).Succeeded.ShouldBeTrue();

        (await Files.MeasureAsync("minecraft/data/world.copy", Cancellation)).ShouldBe(8);
        (await Files.HasFileAsync("minecraft/data/world.copy/region", "r.0.0.mca", Cancellation)).ShouldBeTrue();
        (await Files.FolderExistsAsync("minecraft/data/world.copy/empty", Cancellation)).ShouldBeTrue();
        (await Files.MeasureAsync("minecraft/data/world", Cancellation)).ShouldBe(8);
    }

    [Fact]
    public async Task Moves_a_folder_with_everything_in_it()
    {
        CreateFile("minecraft/data/world/region/r.0.0.mca", 5);
        CreateFolder("minecraft/old");

        (await Files.MoveFolderAsync("minecraft/data/world", "minecraft/old/world", Cancellation)).Succeeded.ShouldBeTrue();

        (await Files.FolderExistsAsync("minecraft/data/world", Cancellation)).ShouldBeFalse();
        (await Files.HasFileAsync("minecraft/old/world/region", "r.0.0.mca", Cancellation)).ShouldBeTrue();
    }

    [Fact]
    public async Task Copies_and_moves_only_a_folder_there_is_to_a_place_that_is_free()
    {
        CreateFile("minecraft/data/world/level.dat");
        CreateFolder("minecraft/data/taken");
        CreateFile("minecraft/data/notes.txt");

        foreach (var change in new Func<string, string, Task<Result>>[]
        {
            (from, to) => Files.CopyFolderAsync(from, to, Cancellation),
            (from, to) => Files.MoveFolderAsync(from, to, Cancellation),
        })
        {
            (await change("minecraft/data/world", "minecraft/data/taken")).Error.ShouldBe(GameDataErrors.FolderTaken("minecraft/data/taken"));
            (await change("minecraft/data/world", "minecraft/data/notes.txt")).Error.ShouldBe(GameDataErrors.FolderTaken("minecraft/data/notes.txt"));
            (await change("minecraft/data/world", "minecraft/gone/world")).Error.ShouldBe(GameDataErrors.FolderMissing("minecraft/gone"));
            (await change("minecraft/data/nether", "minecraft/data/nether2")).Error.ShouldBe(GameDataErrors.FolderMissing("minecraft/data/nether"));
            (await change("minecraft/data", "minecraft/data/world/data")).Error.ShouldBe(GameDataErrors.InvalidFolder);
            (await change("minecraft/data/world", "../world")).Error.ShouldBe(GameDataErrors.InvalidFolder);
            (await change("../minecraft", "minecraft/copy")).Error.ShouldBe(GameDataErrors.InvalidFolder);
        }

        (await Files.HasFileAsync("minecraft/data/world", "level.dat", Cancellation)).ShouldBeTrue();
    }

    [Fact]
    public async Task Deletes_a_folder_with_everything_in_it()
    {
        CreateFile("minecraft/data/world.backup-20261221-093000/region/r.0.0.mca", 5);
        CreateFile("minecraft/data/world/level.dat");

        (await Files.DeleteFolderAsync("minecraft/data/world.backup-20261221-093000", Cancellation)).Succeeded.ShouldBeTrue();

        (await Files.FolderExistsAsync("minecraft/data/world.backup-20261221-093000", Cancellation)).ShouldBeFalse();
        (await Files.HasFileAsync("minecraft/data/world", "level.dat", Cancellation)).ShouldBeTrue();
        (await Files.DeleteFolderAsync("minecraft/data/nether", Cancellation)).Error.ShouldBe(GameDataErrors.FolderMissing("minecraft/data/nether"));
    }

    [Fact]
    public async Task Deletes_the_files_in_a_folder_whose_names_match_but_none_further_in()
    {
        CreateFile("enshrouded/data/steamapps/appmanifest_2278520.acf");
        CreateFile("enshrouded/data/steamapps/appmanifest_1007.acf");
        CreateFile("enshrouded/data/steamapps/libraryfolders.vdf");
        CreateFile("enshrouded/data/steamapps/common/appmanifest_9.acf");
        CreateFolder("enshrouded/data/steamapps/appmanifest_folder.acf");

        var deleted = await Files.DeleteFilesAsync("enshrouded/data/steamapps", "appmanifest_*.acf", Cancellation);

        deleted.Value.ShouldBe(2);
        (await Files.HasFileAsync("enshrouded/data/steamapps", "appmanifest_*.acf", Cancellation)).ShouldBeFalse();
        (await Files.HasFileAsync("enshrouded/data/steamapps", "libraryfolders.vdf", Cancellation)).ShouldBeTrue();
        (await Files.HasFileAsync("enshrouded/data/steamapps/common", "appmanifest_9.acf", Cancellation)).ShouldBeTrue();
        (await Files.FolderExistsAsync("enshrouded/data/steamapps/appmanifest_folder.acf", Cancellation)).ShouldBeTrue();
        (await Files.DeleteFilesAsync("enshrouded/data/steamapps", "appmanifest_*.acf", Cancellation)).Value.ShouldBe(0);
        (await Files.DeleteFilesAsync("enshrouded/data/nothing", "*", Cancellation)).Error.ShouldBe(GameDataErrors.FolderMissing("enshrouded/data/nothing"));
    }

    [Fact]
    public async Task Writes_a_new_file_and_reads_it_back()
    {
        CreateFolder("minecraft/data");
        var bytes = Enumerable.Range(0, 1000).Select(number => (byte)number).ToArray();

        (await Files.WriteFileAsync("minecraft/data/upload.zip", new MemoryStream(bytes), 1000, Cancellation)).Value.ShouldBe(1000);

        (await Files.MeasureAsync("minecraft/data", Cancellation)).ShouldBe(1000);
        await using var read = (await Files.OpenFileAsync("minecraft/data/upload.zip", Cancellation)).Value;
        using var copy = new MemoryStream();
        await read.CopyToAsync(copy, Cancellation);
        copy.ToArray().ShouldBe(bytes);
    }

    [Fact]
    public async Task Keeps_nothing_of_a_file_that_holds_more_than_allowed()
    {
        CreateFolder("minecraft/data");

        (await Files.WriteFileAsync("minecraft/data/upload.zip", new MemoryStream(new byte[1000]), 999, Cancellation)).Error
            .ShouldBe(GameDataErrors.TooLarge("minecraft/data/upload.zip", 999));

        (await Files.HasFileAsync("minecraft/data", "upload.zip", Cancellation)).ShouldBeFalse();
    }

    [Fact]
    public async Task Makes_files_and_folders_only_where_nothing_is_yet_in_a_folder_there_is()
    {
        CreateFile("minecraft/data/world/level.dat", 3);

        (await Files.CreateFolderAsync("minecraft/data/.upload", Cancellation)).Succeeded.ShouldBeTrue();
        (await Files.FolderExistsAsync("minecraft/data/.upload", Cancellation)).ShouldBeTrue();
        (await Files.CreateFolderAsync(".upload", Cancellation)).Succeeded.ShouldBeTrue();
        (await Files.CreateFolderAsync("minecraft/data/world", Cancellation)).Error.ShouldBe(GameDataErrors.FolderTaken("minecraft/data/world"));
        (await Files.CreateFolderAsync("minecraft/data/world/level.dat", Cancellation)).Error.ShouldBe(GameDataErrors.FolderTaken("minecraft/data/world/level.dat"));
        (await Files.CreateFolderAsync("minecraft/nothing/upload", Cancellation)).Error.ShouldBe(GameDataErrors.FolderMissing("minecraft/nothing"));
        (await Files.WriteFileAsync("minecraft/data/world/level.dat", new MemoryStream(new byte[5]), 5, Cancellation)).Error
            .ShouldBe(GameDataErrors.FolderTaken("minecraft/data/world/level.dat"));
        (await Files.WriteFileAsync("minecraft/data/world", new MemoryStream(new byte[5]), 5, Cancellation)).Error
            .ShouldBe(GameDataErrors.FolderTaken("minecraft/data/world"));
        (await Files.WriteFileAsync("minecraft/nothing/upload.zip", new MemoryStream(new byte[5]), 5, Cancellation)).Error
            .ShouldBe(GameDataErrors.FolderMissing("minecraft/nothing"));
        (await Files.MeasureAsync("minecraft/data/world", Cancellation)).ShouldBe(3);
    }

    [Fact]
    public async Task Opens_only_a_file_there_is()
    {
        CreateFile("minecraft/data/world/level.dat", 3);

        (await Files.OpenFileAsync("minecraft/data/world/session.lock", Cancellation)).Error.ShouldBe(GameDataErrors.FileMissing("minecraft/data/world/session.lock"));
        (await Files.OpenFileAsync("minecraft/data/world", Cancellation)).Error.ShouldBe(GameDataErrors.FileMissing("minecraft/data/world"));
        (await Files.OpenFileAsync("minecraft/nothing/level.dat", Cancellation)).Error.ShouldBe(GameDataErrors.FileMissing("minecraft/nothing/level.dat"));
    }

    [Fact]
    public async Task Takes_paths_and_names_as_long_as_Linux_does()
    {
        CreateFolder("minecraft/data");
        var path = "minecraft/data";
        for (var depth = 0; depth < 4; depth++)
        {
            path += "/" + new string((char)('a' + depth), 100);
            (await Files.CreateFolderAsync(path, Cancellation)).Succeeded.ShouldBeTrue();
        }

        var longest = $"{path}/{new string('z', GameFolder.MaxNameLength)}";
        (await Files.WriteFileAsync(longest, new MemoryStream([1]), 1, Cancellation)).Value.ShouldBe(1);
        (await Files.MeasureAsync("minecraft/data", Cancellation)).ShouldBe(1);
        (await Files.WriteFileAsync($"{path}/{new string('z', GameFolder.MaxNameLength + 1)}", new MemoryStream([1]), 1, Cancellation)).Error
            .ShouldBe(GameDataErrors.InvalidFolder);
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
        CreateFile("minecraft/level.dat", 3);

        (await Files.FolderExistsAsync(path, Cancellation)).ShouldBeFalse();
        (await Files.HasFileAsync(path, "level.dat", Cancellation)).ShouldBeFalse();
        (await Files.MeasureAsync(path, Cancellation)).ShouldBe(0);
        (await Files.DeleteFolderAsync(path, Cancellation)).Error.ShouldBe(GameDataErrors.InvalidFolder);
        (await Files.DeleteFilesAsync(path, "*", Cancellation)).Error.ShouldBe(GameDataErrors.InvalidFolder);
        (await Files.CreateFolderAsync(path, Cancellation)).Error.ShouldBe(GameDataErrors.InvalidFolder);
        (await Files.WriteFileAsync(path, new MemoryStream(new byte[1]), 1, Cancellation)).Error.ShouldBe(GameDataErrors.InvalidFolder);
        (await Files.OpenFileAsync(path, Cancellation)).Error.ShouldBe(GameDataErrors.InvalidFolder);
        (await Files.HasFileAsync("minecraft", "level.dat", Cancellation)).ShouldBeTrue();
    }
}

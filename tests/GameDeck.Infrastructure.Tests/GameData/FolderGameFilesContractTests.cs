using System.Runtime.Versioning;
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

    protected override void CreateFile(string path, int size = 0)
    {
        var file = new FileInfo(Path.Combine(_root.FullName, path));
        file.Directory!.Create();
        File.WriteAllBytes(file.FullName, new byte[size]);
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

    [Fact]
    public async Task Leaves_links_out_of_copies_and_sizes_and_takes_them_away_without_following_them()
    {
        File.WriteAllBytes(Path.Combine(_outside.FullName, "secret"), new byte[100]);
        CreateFile("minecraft/data/world/level.dat", 3);
        Directory.CreateSymbolicLink(Path.Combine(_root.FullName, "minecraft/data/world/elsewhere"), _outside.FullName);
        File.CreateSymbolicLink(Path.Combine(_root.FullName, "minecraft/data/world/secret.dat"), Path.Combine(_outside.FullName, "secret"));

        (await Files.MeasureAsync("minecraft/data/world", Cancellation)).ShouldBe(3);
        (await Files.CopyFolderAsync("minecraft/data/world", "minecraft/data/world.copy", Cancellation)).Succeeded.ShouldBeTrue();
        Directory.EnumerateFileSystemEntries(Path.Combine(_root.FullName, "minecraft/data/world.copy")).Select(Path.GetFileName).ShouldBe(["level.dat"]);
        (await Files.DeleteFilesAsync("minecraft/data/world", "*.dat", Cancellation)).Value.ShouldBe(1);
        (await Files.DeleteFolderAsync("minecraft/data/world", Cancellation)).Succeeded.ShouldBeTrue();

        File.Exists(Path.Combine(_outside.FullName, "secret")).ShouldBeTrue();
        Directory.Exists(Path.Combine(_root.FullName, "minecraft/data/world")).ShouldBeFalse();
    }

    [Fact]
    public async Task Changes_nothing_through_a_link()
    {
        Directory.CreateDirectory(Path.Combine(_outside.FullName, "world"));
        CreateFolder("minecraft/data");
        Directory.CreateSymbolicLink(Path.Combine(_root.FullName, "minecraft/data/world"), Path.Combine(_outside.FullName, "world"));

        (await Files.MoveFolderAsync("minecraft/data/world", "minecraft/data/world.old", Cancellation)).Error.ShouldBe(GameDataErrors.FolderMissing("minecraft/data/world"));
        (await Files.DeleteFolderAsync("minecraft/data/world", Cancellation)).Error.ShouldBe(GameDataErrors.FolderMissing("minecraft/data/world"));
        (await Files.CopyFolderAsync("minecraft/data", "minecraft/data-copy", Cancellation)).Succeeded.ShouldBeTrue();
        (await Files.MoveFolderAsync("minecraft/data-copy", "minecraft/data/world/moved", Cancellation)).Error.ShouldBe(GameDataErrors.FolderMissing("minecraft/data/world"));

        Directory.Exists(Path.Combine(_outside.FullName, "world")).ShouldBeTrue();
        Directory.EnumerateFileSystemEntries(Path.Combine(_outside.FullName, "world")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Writes_and_reads_nothing_through_a_link()
    {
        File.WriteAllBytes(Path.Combine(_outside.FullName, "secret"), [1, 2, 3]);
        CreateFolder("minecraft/data");
        Directory.CreateSymbolicLink(Path.Combine(_root.FullName, "minecraft/data/elsewhere"), _outside.FullName);
        File.CreateSymbolicLink(Path.Combine(_root.FullName, "minecraft/data/secret"), Path.Combine(_outside.FullName, "secret"));

        (await Files.WriteFileAsync("minecraft/data/elsewhere/upload.zip", new MemoryStream([9]), 1, Cancellation)).Error.ShouldBe(GameDataErrors.FolderMissing("minecraft/data/elsewhere"));
        (await Files.WriteFileAsync("minecraft/data/secret", new MemoryStream([9]), 1, Cancellation)).Error.ShouldBe(GameDataErrors.FolderTaken("minecraft/data/secret"));
        (await Files.CreateFolderAsync("minecraft/data/elsewhere/upload", Cancellation)).Error.ShouldBe(GameDataErrors.FolderMissing("minecraft/data/elsewhere"));
        (await Files.OpenFileAsync("minecraft/data/secret", Cancellation)).Error.ShouldBe(GameDataErrors.FileMissing("minecraft/data/secret"));
        (await Files.OpenFileAsync("minecraft/data/elsewhere/secret", Cancellation)).Error.ShouldBe(GameDataErrors.FileMissing("minecraft/data/elsewhere/secret"));

        Directory.EnumerateFileSystemEntries(_outside.FullName).Select(Path.GetFileName).ShouldBe(["secret"]);
        File.ReadAllBytes(Path.Combine(_outside.FullName, "secret")).ShouldBe([1, 2, 3]);
    }

    // Permissions as Linux has them, where the panel runs.
    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task Takes_a_copy_cut_short_away_again()
    {
        CreateFile("minecraft/data/world/level.dat", 3);
        CreateFile("minecraft/data/world/region/r.0.0.mca", 5);
        var unreadable = Path.Combine(_root.FullName, "minecraft/data/world/region");
        File.SetUnixFileMode(unreadable, UnixFileMode.None);
        try
        {
            var copied = await Files.CopyFolderAsync("minecraft/data/world", "minecraft/data/world.copy", Cancellation);

            copied.Error!.Code.ShouldBe("game-data.unchangeable");
            Directory.Exists(Path.Combine(_root.FullName, "minecraft/data/world.copy")).ShouldBeFalse();
        }
        finally
        {
            File.SetUnixFileMode(unreadable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}

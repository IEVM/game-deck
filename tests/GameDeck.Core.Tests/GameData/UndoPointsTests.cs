using GameDeck.Core.GameData;
using GameDeck.Simulation.GameData;
using Microsoft.Extensions.Time.Testing;

namespace GameDeck.Core.Tests.GameData;

/// <summary>In a simulated game data folder, on 21 December 2026 at 09:30 UTC.</summary>
public sealed class UndoPointsTests
{
    private const string World = "minecraft/data/world";

    private readonly SimulatedGameFiles _files = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 9, 30, 0, TimeSpan.Zero));
    private readonly UndoPoints _points;

    public UndoPointsTests()
    {
        _points = new UndoPoints(_files, _time);
        _files.AddFile($"{World}/level.dat", 3);
        _files.AddFile($"{World}/region/r.0.0.mca", 5);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Copies_the_world_next_to_it_named_for_when()
    {
        var copied = await _points.CopyAsync(World, Cancellation);

        copied.Value.ShouldBe(new UndoPoint("minecraft/data/world.backup-20261221-093000", _time.GetUtcNow(), 8));
        (await _files.MeasureAsync(World, Cancellation)).ShouldBe(8);
        (await _points.ListAsync(World, Cancellation)).ShouldBe([copied.Value]);
    }

    [Fact]
    public async Task Numbers_the_undo_points_made_in_the_same_second()
    {
        _time.Advance(TimeSpan.FromMilliseconds(400));

        var first = await _points.CopyAsync(World, Cancellation);
        var second = await _points.CopyAsync(World, Cancellation);

        first.Value.Folder.ShouldBe("minecraft/data/world.backup-20261221-093000");
        second.Value.Folder.ShouldBe("minecraft/data/world.backup-20261221-093000-2");
        second.Value.At.ShouldBe(new DateTimeOffset(2026, 12, 21, 9, 30, 0, TimeSpan.Zero));
        (await _points.ListAsync(World, Cancellation)).Select(point => point.Folder).ShouldBe([second.Value.Folder, first.Value.Folder]);
    }

    [Fact]
    public async Task Keeps_the_newest_three()
    {
        for (var minute = 0; minute < 5; minute++)
        {
            (await _points.CopyAsync(World, Cancellation)).Succeeded.ShouldBeTrue();
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        (await _points.ListAsync(World, Cancellation)).Select(point => point.Folder).ShouldBe(
        [
            "minecraft/data/world.backup-20261221-093400",
            "minecraft/data/world.backup-20261221-093300",
            "minecraft/data/world.backup-20261221-093200",
        ]);
    }

    [Fact]
    public async Task Copies_only_with_room_to_spare_on_the_disk()
    {
        _files.FreeSpace = UndoPoints.Reserve + 7;

        var copied = await _points.CopyAsync(World, Cancellation);

        copied.Error.ShouldBe(GameDataErrors.NoRoom(World, 8, UndoPoints.Reserve + 7));
        copied.Error!.Message.ShouldBe("There is no room for an undo point of minecraft/data/world: it needs 0 MiB, with 512 MiB to spare, and the disk has 512 MiB free. Make room, then try again.");
        (await _points.ListAsync(World, Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Says_when_there_is_no_world_to_copy() =>
        (await _points.CopyAsync("minecraft/data/nether", Cancellation)).Error.ShouldBe(GameDataErrors.FolderMissing("minecraft/data/nether"));

    [Fact]
    public async Task Puts_a_folder_in_the_worlds_place_and_keeps_the_world_as_an_undo_point()
    {
        _files.AddFile("minecraft/data/.upload/world/level.dat", 5);

        var replaced = await _points.ReplaceAsync(World, "minecraft/data/.upload/world", Cancellation);

        replaced.Value.ShouldBe(new UndoPoint("minecraft/data/world.backup-20261221-093000", _time.GetUtcNow(), 8));
        (await _files.MeasureAsync(World, Cancellation)).ShouldBe(5);
        (await _files.FolderExistsAsync("minecraft/data/.upload/world", Cancellation)).ShouldBeFalse();
    }

    [Fact]
    public async Task Puts_a_folder_where_there_is_no_world_and_keeps_nothing()
    {
        _files.Remove(World);
        _files.AddFile("minecraft/data/.upload/world/level.dat", 5);

        (await _points.ReplaceAsync(World, "minecraft/data/.upload/world", Cancellation)).Value.ShouldBeNull();

        (await _files.MeasureAsync(World, Cancellation)).ShouldBe(5);
        (await _points.ListAsync(World, Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Puts_an_undo_point_back_and_keeps_the_world_it_replaces_as_one()
    {
        var before = (await _points.CopyAsync(World, Cancellation)).Value;
        _files.AddFile($"{World}/region/r.1.0.mca", 10);
        _time.Advance(TimeSpan.FromMinutes(5));

        var restored = await _points.RestoreAsync(World, before.Folder, Cancellation);

        restored.Value.ShouldBe(new UndoPoint("minecraft/data/world.backup-20261221-093500", _time.GetUtcNow(), 18));
        (await _files.MeasureAsync(World, Cancellation)).ShouldBe(8);
        (await _points.ListAsync(World, Cancellation)).ShouldBe([restored.Value!]);
    }

    [Fact]
    public async Task Puts_an_undo_point_back_where_there_is_no_world()
    {
        var point = (await _points.CopyAsync(World, Cancellation)).Value;
        _files.Remove(World);

        (await _points.RestoreAsync(World, point.Folder, Cancellation)).Value.ShouldBeNull();

        (await _files.MeasureAsync(World, Cancellation)).ShouldBe(8);
        (await _points.ListAsync(World, Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Keeps_the_world_where_it_is_if_the_undo_point_cannot_be_put_back()
    {
        var point = (await _points.CopyAsync(World, Cancellation)).Value;
        _time.Advance(TimeSpan.FromMinutes(5));
        _files.RefuseChangesTo(point.Folder);

        var restored = await _points.RestoreAsync(World, point.Folder, Cancellation);

        restored.Error!.Code.ShouldBe("game-data.unchangeable");
        (await _files.MeasureAsync(World, Cancellation)).ShouldBe(8);
        (await _points.ListAsync(World, Cancellation)).Select(found => found.Folder).ShouldBe([point.Folder]);
    }

    [Theory]
    [InlineData("minecraft/data/world.backup-notes")]
    [InlineData("minecraft/data/nether.backup-20261221-093000")]
    [InlineData("minecraft/data/world")]
    [InlineData("../world.backup-20261221-093000")]
    public async Task Puts_back_only_an_undo_point_of_the_world(string folder)
    {
        _files.AddFolder("minecraft/data/world.backup-notes");
        _files.AddFolder("minecraft/data/nether.backup-20261221-093000");

        (await _points.RestoreAsync(World, folder, Cancellation)).Error.ShouldBe(GameDataErrors.NotAnUndoPoint(folder));
        (await _files.MeasureAsync(World, Cancellation)).ShouldBe(8);
    }

    [Fact]
    public async Task Lists_only_folders_named_for_the_world_and_a_time_newest_first()
    {
        foreach (var folder in new[]
        {
            "world.backup-20261220-080000",
            "world.backup-20261221-080000-2",
            "world.backup-20261221-080000",
            "world.backup-20261221-080000-10",
            "world.backup-20261221-080000-1",
            "world.backup-20261321-080000",
            "world.backup-yesterday",
            "worldly.backup-20261221-080000",
        })
        {
            _files.AddFolder($"minecraft/data/{folder}");
        }

        (await _points.ListAsync(World, Cancellation)).Select(point => point.Folder[("minecraft/data/".Length)..]).ShouldBe(
        [
            "world.backup-20261221-080000-10",
            "world.backup-20261221-080000-2",
            "world.backup-20261221-080000",
            "world.backup-20261220-080000",
        ]);
    }

    [Fact]
    public async Task Makes_the_undo_points_of_a_world_that_is_the_whole_data_folder_next_to_it()
    {
        _files.AddFile("valheim/worlds_local/Dedicated.db", 4);

        var copied = await _points.CopyAsync("valheim", Cancellation);

        copied.Value.Folder.ShouldBe("valheim.backup-20261221-093000");
        (await _files.MeasureAsync("valheim.backup-20261221-093000/worlds_local", Cancellation)).ShouldBe(4);
    }
}

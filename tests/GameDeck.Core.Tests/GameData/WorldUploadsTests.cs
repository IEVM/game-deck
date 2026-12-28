using System.IO.Compression;
using GameDeck.Core.Activity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.GameData;

/// <summary>
/// Minecraft, with its world in minecraft/data/world, and uploads held to 4000 bytes
/// packed, 100 unpacked and 10 files and folders, so a test can reach each limit.
/// </summary>
public sealed class WorldUploadsTests : IAsyncLifetime
{
    private const string World = "minecraft/data/world";

    // The clock stands at 2026-12-14 12:00 UTC, so the world from before becomes this one.
    private const string Before = World + ".backup-20261214-120000";

    private const string Minecraft = """
        schema: 1
        id: minecraft
        name: Minecraft
        world:
          folder: world
          marker: level.dat
        """;

    private static readonly WorldUploadLimits _limits = new(4000, 100, 10);

    private TestServices _services = null!;
    private Actor _owner = null!;
    private ServerOperations _operations = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedGameFiles Files => _services.Provider.GetRequiredService<SimulatedGameFiles>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync(services => services.AddSingleton(_limits));
        _owner = await _services.CreateOwnerAsync();
        _operations = _services.Provider.GetRequiredService<ServerOperations>();
        await _services.UseCatalogAsync([new CatalogFile("minecraft.yaml", Minecraft)]);
        await _services.StartContainerMonitorAsync();
        Files.AddFile($"{World}/level.dat", 5);
        Files.AddFile("minecraft/data/server.properties", 1);
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Puts_an_uploaded_world_in_place_while_the_server_is_stopped_and_starts_it_again()
    {
        var server = await AdoptAsync(ContainerState.Running);

        (await UploadAsync(_owner, server, Zip(("world/level.dat", 10), ("world/region/r.0.0.mca", 20)))).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        Files.Files().ShouldBe(
            [$"{Before}/level.dat", $"{World}/level.dat", $"{World}/region/r.0.0.mca", "minecraft/data/server.properties"],
            ignoreOrder: true);
        (await Files.MeasureAsync(World, Cancellation)).ShouldBe(30);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.WorldUploaded);
        logged.ActorName.ShouldBe(TestAccounts.OwnerName);
        logged.SubjectName.ShouldBe("Minecraft");
        logged.Details.ShouldBe($"2 files, less than 1 MiB; the world before is undo point {Before}");
    }

    [Fact]
    public async Task Finds_the_world_at_the_top_of_the_zip_and_leaves_a_server_that_was_off_off()
    {
        var server = await AdoptAsync(ContainerState.Exited);
        Files.Remove(World);

        (await UploadAsync(_owner, server, Zip(("level.dat", 10), ("__MACOSX/._level.dat", 4)))).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await StateOfAsync()).ShouldBe(ContainerState.Exited);
        Files.Files().ShouldBe([$"{World}/level.dat", "minecraft/data/server.properties"], ignoreOrder: true);
        (await LatestActivityAsync()).Details.ShouldBe("1 file, less than 1 MiB; there was no world before");
    }

    [Fact]
    public async Task Takes_the_world_nearest_the_top_of_the_zip()
    {
        var server = await AdoptAsync(ContainerState.Running);

        (await UploadAsync(_owner, server, Zip(("saves/mine/level.dat", 10), ("saves/mine/old/level.dat", 7)))).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        Files.Files().ShouldContain($"{World}/old/level.dat");
        (await Files.MeasureAsync(World, Cancellation)).ShouldBe(17);
    }

    [Fact]
    public async Task A_zip_without_a_world_leaves_the_server_and_its_world_as_they_were()
    {
        var server = await AdoptAsync(ContainerState.Running);

        (await UploadAsync(_owner, server, Zip(("world/level.json", 10)))).Succeeded.ShouldBeTrue();

        await FailedAsync(server, WorldUploadErrors.NotTaken(WorldUploadErrors.NoWorld("level.dat")));
        await ShouldBeAsItWasAsync();
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.WorldUploadFailed);
    }

    [Fact]
    public async Task A_zip_with_two_worlds_as_near_the_top_is_refused()
    {
        var server = await AdoptAsync(ContainerState.Running);

        (await UploadAsync(_owner, server, Zip(("one/level.dat", 1), ("two/level.dat", 1)))).Succeeded.ShouldBeTrue();

        await FailedAsync(server, WorldUploadErrors.NotTaken(WorldUploadErrors.TwoWorlds("one", "two")));
        await ShouldBeAsItWasAsync();
    }

    [Theory]
    [InlineData("../level.dat")]
    [InlineData("/level.dat")]
    [InlineData("world/../../level.dat")]
    [InlineData("world\\level.dat")]
    [InlineData("C:level.dat")]
    [InlineData("./level.dat")]
    public async Task A_name_that_leads_out_of_the_zip_is_refused(string name)
    {
        var server = await AdoptAsync(ContainerState.Running);

        (await UploadAsync(_owner, server, Zip(("world/level.dat", 1), (name, 1)))).Succeeded.ShouldBeTrue();

        await FailedAsync(server, WorldUploadErrors.NotTaken(WorldUploadErrors.BadName(name)));
        await ShouldBeAsItWasAsync();
    }

    [Fact]
    public async Task A_link_in_the_zip_is_refused()
    {
        var server = await AdoptAsync(ContainerState.Running);
        var zip = Zip(("world/level.dat", 1), ("world/region", 0));
        zip = Patch(zip, "world/region", entry => entry.ExternalAttributes = unchecked((int)0xA1FF0000));

        (await UploadAsync(_owner, server, zip)).Succeeded.ShouldBeTrue();

        await FailedAsync(server, WorldUploadErrors.NotTaken(WorldUploadErrors.Link("world/region")));
        await ShouldBeAsItWasAsync();
    }

    [Fact]
    public async Task A_name_the_zip_holds_twice_is_refused()
    {
        var server = await AdoptAsync(ContainerState.Running);

        (await UploadAsync(_owner, server, Zip(("world/level.dat", 1), ("world/level.dat", 2)))).Succeeded.ShouldBeTrue();

        await FailedAsync(server, WorldUploadErrors.NotTaken(WorldUploadErrors.Twice("world/level.dat")));
        await ShouldBeAsItWasAsync();
    }

    [Fact]
    public async Task A_zip_with_too_many_files_and_folders_is_refused()
    {
        var server = await AdoptAsync(ContainerState.Running);

        (await UploadAsync(_owner, server, Zip([.. Enumerable.Range(0, 11).Select(number => ($"world/{number}.dat", 1))]))).Succeeded.ShouldBeTrue();

        await FailedAsync(server, WorldUploadErrors.NotTaken(WorldUploadErrors.TooManyEntries(10)));
        await ShouldBeAsItWasAsync();
    }

    [Fact]
    public async Task A_zip_that_says_it_unpacks_to_too_much_is_refused_before_it_is_unpacked()
    {
        var server = await AdoptAsync(ContainerState.Running);

        (await UploadAsync(_owner, server, Zip(("world/level.dat", 60), ("world/region/r.0.0.mca", 60)))).Succeeded.ShouldBeTrue();

        await FailedAsync(server, WorldUploadErrors.NotTaken(WorldUploadErrors.TooLargeUnpacked(100)));
        await ShouldBeAsItWasAsync();
    }

    // .NET reads an entry only as far as the zip says it goes, so its checksum gives the
    // rest away; were it to read on, writing it would stop at the limit, as the game data
    // folder's own tests show.
    [Fact]
    public async Task A_zip_that_unpacks_to_more_than_it_says_is_refused()
    {
        var server = await AdoptAsync(ContainerState.Running);
        var zip = Zip(("world/level.dat", 1), ("world/region/r.0.0.mca", 900));
        zip = Lie(zip, "world/region/r.0.0.mca", 9);

        (await UploadAsync(_owner, server, zip)).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        _operations.Find(server.Id)!.Failure!.Message.ShouldStartWith("The upload is not a zip the panel can read: ");
        await ShouldBeAsItWasAsync();
    }

    [Fact]
    public async Task What_is_not_a_zip_is_refused()
    {
        var server = await AdoptAsync(ContainerState.Running);

        (await UploadAsync(_owner, server, [.. Enumerable.Range(0, 100).Select(number => (byte)number)])).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        _operations.Find(server.Id)!.Failure!.Message.ShouldStartWith("The upload is not a zip the panel can read: ");
        await ShouldBeAsItWasAsync();
    }

    [Fact]
    public async Task An_upload_too_large_or_without_its_length_is_refused_before_anything_is_kept()
    {
        var server = await AdoptAsync(ContainerState.Running);

        (await UploadAsync(_owner, server, new byte[4001])).Error.ShouldBe(WorldUploadErrors.TooLarge(4000));
        (await UploadAsync(_owner, server, Zip(("world/level.dat", 1)), length: null)).Error.ShouldBe(WorldUploadErrors.NoLength);

        Files.Files().ShouldBe([$"{World}/level.dat", "minecraft/data/server.properties"], ignoreOrder: true);
        (await Files.ListFoldersInAsync("minecraft/data", ".*", Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task An_upload_that_holds_more_or_less_than_it_says_keeps_nothing()
    {
        var server = await AdoptAsync(ContainerState.Running);
        var zip = Zip(("world/level.dat", 10));

        (await UploadAsync(_owner, server, zip, length: zip.Length + 1)).Error.ShouldBe(WorldUploadErrors.NotAsSaid);
        (await UploadAsync(_owner, server, zip, length: zip.Length - 1)).Error.ShouldBe(WorldUploadErrors.NotAsSaid);

        (await Files.ListFoldersInAsync("minecraft/data", ".*", Cancellation)).ShouldBeEmpty();
        _operations.Find(server.Id).ShouldBeNull();
    }

    [Fact]
    public async Task Without_room_for_the_upload_nothing_is_kept()
    {
        var server = await AdoptAsync(ContainerState.Running);
        var zip = Zip(("world/level.dat", 10));
        Files.FreeSpace = UndoPoints.Reserve + zip.Length - 1;

        (await UploadAsync(_owner, server, zip)).Error.ShouldBe(WorldUploadErrors.NoRoom(zip.Length, Files.FreeSpace));
        (await Files.ListFoldersInAsync("minecraft/data", ".*", Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Needs_the_Files_permission()
    {
        var server = await AdoptAsync(ContainerState.Running);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        await GrantAsync(friend, server, ServerPermissions.All & ~ServerPermissions.Files);

        (await UploadAsync(friend, server, Zip(("world/level.dat", 1)))).Error.ShouldBe(WorldRestoreErrors.NotAllowed("Minecraft"));

        await GrantAsync(friend, server, ServerPermissions.Files);
        (await UploadAsync(friend, server, Zip(("world/level.dat", 1)))).Succeeded.ShouldBeTrue();
        await FinishedAsync(server);
        (await LatestActivityAsync()).ActorName.ShouldBe("anna");
    }

    [Fact]
    public async Task Waits_for_nothing_else_running_on_the_server()
    {
        var server = await AdoptAsync(ContainerState.Running, stopDuration: TimeSpan.FromSeconds(30));
        await using (var scope = _services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerControl>().StopAsync(_owner, server.Id, Cancellation)).Succeeded.ShouldBeTrue();
        }

        (await UploadAsync(_owner, server, Zip(("world/level.dat", 1)))).Error.ShouldBe(ServerErrors.Busy("Minecraft", ServerOperation.Stop));
        (await Files.ListFoldersInAsync("minecraft/data", ".*", Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Takes_away_what_an_upload_left_a_day_ago_but_not_one_still_coming_in()
    {
        var server = await AdoptAsync(ContainerState.Running);
        Files.AddFile("minecraft/data/.world.upload-20261213-115959-0badf00d/upload.zip", 100);
        Files.AddFile("minecraft/data/.world.upload-20261214-115000-cafecafe/upload.zip", 100);

        (await UploadAsync(_owner, server, Zip(("world/level.dat", 1)))).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await Files.ListFoldersInAsync("minecraft/data", ".*", Cancellation)).ShouldBe([".world.upload-20261214-115000-cafecafe"]);
    }

    private async Task ShouldBeAsItWasAsync()
    {
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        Files.Files().ShouldBe([$"{World}/level.dat", "minecraft/data/server.properties"], ignoreOrder: true);
        (await Files.ListFoldersInAsync("minecraft/data", "*", Cancellation)).ShouldBe(["world"]);
    }

    private async Task FailedAsync(ServerSummary server, Error error)
    {
        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        _operations.Find(server.Id)!.Failure.ShouldBe(error);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.WorldUploadFailed);
        logged.Details.ShouldBe(error.Message);
    }

    private static byte[] Zip(params (string Name, int Size)[] entries)
    {
        using var packed = new MemoryStream();
        using (var archive = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, size) in entries)
            {
                using var content = archive.CreateEntry(name).Open();
                content.Write(new byte[size]);
            }
        }

        return packed.ToArray();
    }

    // The zip again, with the entry changed as the change says.
    private static byte[] Patch(byte[] zip, string name, Action<ZipArchiveEntry> change)
    {
        using var packed = new MemoryStream();
        packed.Write(zip);
        using (var archive = new ZipArchive(packed, ZipArchiveMode.Update, leaveOpen: true))
        {
            change(archive.GetEntry(name)!);
        }

        return packed.ToArray();
    }

    // The zip, with the entry saying, in its local header and in the central directory, that it unpacks to fewer bytes than it does.
    private static byte[] Lie(byte[] zip, string name, int size)
    {
        var bytes = (byte[])zip.Clone();
        var encoded = System.Text.Encoding.UTF8.GetBytes(name);
        for (var at = 0; at < bytes.Length - 4; at++)
        {
            var signature = BitConverter.ToUInt32(bytes, at);
            var (sizeAt, nameAt) = signature switch
            {
                0x04034b50 => (22, 30),
                0x02014b50 => (24, 46),
                _ => (-1, -1),
            };
            if (sizeAt >= 0 && nameAt + encoded.Length <= bytes.Length && bytes.AsSpan(at + nameAt, encoded.Length).SequenceEqual(encoded))
            {
                BitConverter.TryWriteBytes(bytes.AsSpan(at + sizeAt, 4), size);
            }
        }

        return bytes;
    }

    private async Task<ServerSummary> AdoptAsync(ContainerState state, TimeSpan stopDuration = default)
    {
        _services.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = state, StopDuration = stopDuration });
        await Eventually.TrueAsync(() => _services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("minecraft"));

        await using var scope = _services.CreateScope();
        var server = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, "Minecraft", "minecraft", Cancellation)).Value;
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(_owner, server.Id, "minecraft", "minecraft/data", Cancellation)).Succeeded.ShouldBeTrue();
        return server;
    }

    private async Task GrantAsync(Actor friend, ServerSummary server, ServerPermissions permissions)
    {
        await using var scope = _services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(_owner, friend.UserId!.Value, server.Id, permissions, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private Task<Result> UploadAsync(Actor actor, ServerSummary server, byte[] zip) => UploadAsync(actor, server, zip, zip.Length);

    private async Task<Result> UploadAsync(Actor actor, ServerSummary server, byte[] zip, long? length)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<WorldUploads>().UploadAsync(actor, server.Id, new MemoryStream(zip), length, Cancellation);
    }

    private Task FinishedAsync(ServerSummary server) => Eventually.TrueAsync(() => _operations.Find(server.Id) is null);

    private async Task<ContainerState> StateOfAsync() =>
        (await _services.Containers.ListAsync(Cancellation)).Single(container => container.Name == "minecraft").State;

    private async Task<ActivityEntry> LatestActivityAsync() =>
        (await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(1, Cancellation))[0];
}

using System.IO.Compression;
using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Backups;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Backups;

/// <summary>
/// Enshrouded, whose world in enshrouded/data/savegame was backed up to a folder of the
/// backups folder and a B2 bucket the morning before, and to the folder alone this morning.
/// </summary>
public sealed class WorldBackupsTests : IAsyncLifetime
{
    private const string Password = "the backup password the owner kept";
    private const string World = "enshrouded/data/savegame";

    // The clock stands at 2026-12-14 12:00 UTC, so the world from before becomes this one.
    private const string Now = World + ".backup-20261214-120000";

    private const string Enshrouded = """
        schema: 1
        id: enshrouded
        name: Enshrouded
        world:
          folder: savegame
          marker: "*.ksd"
        """;

    private static DateTimeOffset Yesterday { get; } = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset ThisMorning { get; } = new(2026, 12, 14, 6, 0, 0, TimeSpan.Zero);

    private static FolderBackupLocation Ssd { get; } = new("gamedeck");
    private static B2BackupLocation B2 { get; } = new("homelab-backups", "gamedeck", "0055id", "K005secret");

    private readonly TestSecretKey _key = new();
    private TestServices _services = null!;
    private Actor _owner = null!;
    private ServerOperations _operations = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedGameFiles Files => _services.Provider.GetRequiredService<SimulatedGameFiles>();

    private SimulatedBackupStore Backups => _services.Provider.GetRequiredService<SimulatedBackupStore>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync(_key.AddTo);
        _owner = await _services.CreateOwnerAsync();
        _operations = _services.Provider.GetRequiredService<ServerOperations>();
        await _services.UseCatalogAsync([new CatalogFile("enshrouded.yaml", Enshrouded)]);
        await _services.StartContainerMonitorAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public async Task Lists_the_backups_newest_first_with_how_many_destinations_hold_each()
    {
        var server = await WithBackupsAsync(ContainerState.Running);

        var listed = (await ListAsync(_owner, server)).Value;

        listed.Destinations.ShouldBe(2);
        listed.Unreachable.ShouldBe(0);
        listed.Backups.ShouldBe([
            new WorldBackup(ThisMorning, BackupReason.Scheduled, 3000, 1),
            new WorldBackup(Yesterday, BackupReason.ByHand, 2000, 2),
        ]);
    }

    [Fact]
    public async Task Counts_a_destination_it_cannot_reach_and_lists_the_others()
    {
        var server = await WithBackupsAsync(ContainerState.Running);
        Backups.Disconnect(B2);

        var listed = (await ListAsync(_owner, server)).Value;

        listed.Unreachable.ShouldBe(1);
        listed.Backups.Select(backup => backup.Copies).ShouldBe([1, 1]);
    }

    [Fact]
    public async Task Without_destinations_there_are_no_backups()
    {
        var server = await AdoptAsync(ContainerState.Running);

        var listed = (await ListAsync(_owner, server)).Value;
        listed.Destinations.ShouldBe(0);
        listed.Backups.ShouldBeEmpty();
        (await RestoreAsync(_owner, server, Yesterday)).Error.ShouldBe(WorldBackupErrors.NoBackup);
    }

    [Fact]
    public async Task Puts_a_backup_back_while_the_server_is_stopped_and_starts_it_again()
    {
        var server = await WithBackupsAsync(ContainerState.Running);

        (await RestoreAsync(_owner, server, Yesterday)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        Files.Files().ShouldBe(
            [$"{World}/yesterday.ksd", $"{Now}/today.ksd"],
            ignoreOrder: true);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.WorldRestored);
        logged.ActorName.ShouldBe(TestAccounts.OwnerName);
        logged.SubjectName.ShouldBe("Enshrouded");
        logged.Details.ShouldBe($"put back the backup of 2026-12-13 09:00:00 UTC from Second SSD; the world before is undo point {Now}");
    }

    [Fact]
    public async Task A_server_that_was_off_stays_off()
    {
        var server = await WithBackupsAsync(ContainerState.Exited);

        (await RestoreAsync(_owner, server, ThisMorning)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await StateOfAsync()).ShouldBe(ContainerState.Exited);
        Files.Files().ShouldContain($"{World}/today.ksd");
    }

    [Fact]
    public async Task Takes_the_backup_from_the_next_destination_if_one_fails()
    {
        var server = await WithBackupsAsync(ContainerState.Running);
        Backups.Damage(Ssd);

        (await RestoreAsync(_owner, server, Yesterday)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        Files.Files().ShouldContain($"{World}/yesterday.ksd");
        (await LatestActivityAsync()).Details!.ShouldStartWith("put back the backup of 2026-12-13 09:00:00 UTC from B2;");
    }

    [Fact]
    public async Task If_no_destination_gives_the_backup_the_world_is_as_it_was()
    {
        var server = await WithBackupsAsync(ContainerState.Running);
        Backups.Damage(Ssd);
        Backups.Damage(B2);

        (await RestoreAsync(_owner, server, Yesterday)).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        var failure = _operations.Find(server.Id)!.Failure!;
        failure.Message.ShouldBe("Could not get the backup from any destination that has it, so the world is as it was. The owner can see why in the activity log.");
        failure.Details.ShouldBe(
            "Could not get the backup, so the world is as it was. "
            + $"From Second SSD: {BackupErrors.NotRestored(Ssd, "its data is damaged.").Message} "
            + $"From B2: {BackupErrors.NotRestored(B2, "its data is damaged.").Message}");
        Files.Files().ShouldBe([$"{World}/today.ksd"]);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.WorldRestoreFailed);
        logged.Details.ShouldBe(failure.Details);
    }

    [Fact]
    public async Task Puts_back_only_a_backup_that_holds_a_world_of_the_game()
    {
        var server = await WithBackupsAsync(ContainerState.Running);
        Files.Remove(World);
        Files.AddFile($"{World}/notes.txt", 10);
        var at = ThisMorning.AddHours(1);
        await BackUpAsync(Ssd, server, at, BackupReason.ByHand);
        Files.Remove(World);
        Files.AddFile($"{World}/today.ksd", 3000);

        (await RestoreAsync(_owner, server, at)).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        _operations.Find(server.Id)!.Failure.ShouldBe(WorldBackupErrors.NoWorld("*.ksd"));
        Files.Files().ShouldBe([$"{World}/today.ksd"]);
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task Needs_room_for_the_backup_and_some_to_spare()
    {
        var server = await WithBackupsAsync(ContainerState.Running);
        Files.FreeSpace = UndoPoints.Reserve + 1000;

        (await RestoreAsync(_owner, server, Yesterday)).Error.ShouldBe(WorldBackupErrors.NoRoom(2000, UndoPoints.Reserve + 1000));
        (await RestoreAsync(_owner, server, Yesterday.AddSeconds(1))).Error.ShouldBe(WorldBackupErrors.NoBackup);
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task Needs_the_Files_permission()
    {
        var server = await WithBackupsAsync(ContainerState.Running);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        await GrantAsync(friend, server, ServerPermissions.All & ~ServerPermissions.Files);

        (await ListAsync(friend, server)).Error.ShouldBe(WorldRestoreErrors.NotAllowed("Enshrouded"));
        (await RestoreAsync(friend, server, Yesterday)).Error.ShouldBe(WorldRestoreErrors.NotAllowed("Enshrouded"));

        await GrantAsync(friend, server, ServerPermissions.Files);
        (await ListAsync(friend, server)).Value.Backups.Count.ShouldBe(2);
        (await RestoreAsync(friend, server, Yesterday)).Succeeded.ShouldBeTrue();
        await FinishedAsync(server);
        (await LatestActivityAsync()).ActorName.ShouldBe("anna");
    }

    [Fact]
    public async Task Downloads_a_backup_as_a_zip_while_the_server_runs_on()
    {
        var server = await WithBackupsAsync(ContainerState.Running);

        var download = (await DownloadAsync(_owner, server, Yesterday)).Value;
        using var output = new MemoryStream();
        (await download.WriteToAsync(output, Cancellation)).Succeeded.ShouldBeTrue();

        download.FileName.ShouldBe("enshrouded-20261213-090000.zip");
        FilesIn(output).ShouldBe(new Dictionary<string, long> { ["yesterday.ksd"] = 2000 });
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        _operations.Find(server.Id).ShouldBeNull();
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.BackupDownloaded);
        logged.ActorName.ShouldBe(TestAccounts.OwnerName);
        logged.SubjectName.ShouldBe("Enshrouded");
        logged.Details!.ShouldStartWith("the backup of 2026-12-13 09:00:00 UTC from Second SSD, ");
    }

    [Fact]
    public async Task Downloads_from_the_next_destination_if_one_fails_before_sending_anything()
    {
        var server = await WithBackupsAsync(ContainerState.Running);
        Backups.Damage(Ssd);

        var download = (await DownloadAsync(_owner, server, Yesterday)).Value;
        using var output = new MemoryStream();
        (await download.WriteToAsync(output, Cancellation)).Succeeded.ShouldBeTrue();

        FilesIn(output).Keys.ShouldBe(["yesterday.ksd"]);
        (await LatestActivityAsync()).Details!.ShouldStartWith("the backup of 2026-12-13 09:00:00 UTC from B2, ");
    }

    [Fact]
    public async Task A_download_no_destination_gives_says_why_to_the_owner_only()
    {
        var server = await WithBackupsAsync(ContainerState.Running);
        Backups.Damage(Ssd);

        var download = (await DownloadAsync(_owner, server, ThisMorning)).Value;
        using var output = new MemoryStream();
        var failure = (await download.WriteToAsync(output, Cancellation)).Error!;

        failure.Message.ShouldBe("Could not get the backup from any destination that has it. Try again later, or ask the owner to look at the backup destinations.");
        failure.Details.ShouldBe($"Could not get the backup. From Second SSD: {BackupErrors.NotRestored(Ssd, "its data is damaged.").Message}");
        output.Length.ShouldBe(0);
        (await LatestActivityAsync()).Action.ShouldNotBe(ActivityAction.BackupDownloaded);
    }

    [Fact]
    public async Task Downloads_only_a_backup_there_is_for_one_who_may_change_the_files()
    {
        var server = await WithBackupsAsync(ContainerState.Running);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        await GrantAsync(friend, server, ServerPermissions.All & ~ServerPermissions.Files);

        (await DownloadAsync(friend, server, Yesterday)).Error.ShouldBe(WorldRestoreErrors.NotAllowed("Enshrouded"));
        (await DownloadAsync(_owner, server, Yesterday.AddSeconds(1))).Error.ShouldBe(WorldBackupErrors.NoBackup);
    }

    [Fact]
    public async Task Waits_for_nothing_else_running_on_the_server()
    {
        var server = await WithBackupsAsync(ContainerState.Running, stopDuration: TimeSpan.FromSeconds(30));
        await using (var scope = _services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerControl>().StopAsync(_owner, server.Id, Cancellation)).Succeeded.ShouldBeTrue();
        }

        (await RestoreAsync(_owner, server, Yesterday)).Error.ShouldBe(ServerErrors.Busy("Enshrouded", ServerOperation.Stop));
    }

    // Yesterday's backup, by hand, to both destinations; this morning's, scheduled, to the
    // folder alone; and the world as it is now.
    private async Task<ServerSummary> WithBackupsAsync(ContainerState state, TimeSpan stopDuration = default)
    {
        var server = await AdoptAsync(state, stopDuration);
        await AddAsync("Second SSD", Ssd, Password);
        await AddAsync("B2", B2, null);

        Files.AddFile($"{World}/yesterday.ksd", 2000);
        await BackUpAsync(Ssd, server, Yesterday, BackupReason.ByHand);
        await BackUpAsync(B2, server, Yesterday, BackupReason.ByHand);
        Files.Remove(World);
        Files.AddFile($"{World}/today.ksd", 3000);
        await BackUpAsync(Ssd, server, ThisMorning, BackupReason.Scheduled);
        return server;
    }

    private async Task<ServerSummary> AdoptAsync(ContainerState state, TimeSpan stopDuration = default)
    {
        _services.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server")
        {
            State = state,
            StopDuration = stopDuration,
        });
        await Eventually.TrueAsync(() => _services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("enshrouded"));

        Files.AddFolder("enshrouded/data");
        await using var scope = _services.CreateScope();
        var server = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, "Enshrouded", "enshrouded", Cancellation)).Value;
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(_owner, server.Id, "enshrouded", "enshrouded/data", Cancellation)).Succeeded.ShouldBeTrue();
        return server;
    }

    private async Task AddAsync(string name, BackupLocation location, string? password)
    {
        await using var scope = _services.CreateScope();
        var added = await scope.ServiceProvider.GetRequiredService<BackupDestinations>().AddAsync(_owner, name, location, password, Cancellation);
        added.Succeeded.ShouldBeTrue(added.Error?.Message);
    }

    private async Task BackUpAsync(BackupLocation location, ServerSummary server, DateTimeOffset at, BackupReason reason)
    {
        var made = await Backups.BackUpAsync(new BackupRepository(location, Password), new BackupRequest(server.Id, World, reason, at), Cancellation);
        made.Succeeded.ShouldBeTrue(made.Error?.Message);
    }

    private async Task GrantAsync(Actor friend, ServerSummary server, ServerPermissions permissions)
    {
        await using var scope = _services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(_owner, friend.UserId!.Value, server.Id, permissions, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task<Result<WorldBackupList>> ListAsync(Actor actor, ServerSummary server)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<WorldBackups>().ListAsync(actor, server.Id, Cancellation);
    }

    private async Task<Result> RestoreAsync(Actor actor, ServerSummary server, DateTimeOffset at)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<WorldBackups>().RestoreAsync(actor, server.Id, at, Cancellation);
    }

    private async Task<Result<WorldBackupDownload>> DownloadAsync(Actor actor, ServerSummary server, DateTimeOffset at)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<WorldBackups>().DownloadAsync(actor, server.Id, at, Cancellation);
    }

    private static Dictionary<string, long> FilesIn(MemoryStream zip)
    {
        zip.Position = 0;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        return archive.Entries.ToDictionary(entry => entry.FullName, entry => entry.Length);
    }

    private Task FinishedAsync(ServerSummary server) => Eventually.TrueAsync(() => _operations.Find(server.Id) is null);

    private async Task<ContainerState> StateOfAsync() =>
        (await _services.Containers.ListAsync(Cancellation)).Single(container => container.Name == "enshrouded").State;

    private async Task<ActivityEntry> LatestActivityAsync() =>
        (await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation))[0];
}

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
/// Enshrouded, with its world of 3 MiB in enshrouded/data/savegame, and two destinations to
/// back it up to: a folder of the backups folder, and a B2 bucket.
/// </summary>
public sealed class ServerBackupsTests : IAsyncLifetime
{
    private const string Password = "the backup password the owner kept";
    private const string World = "enshrouded/data/savegame";

    private const string Enshrouded = """
        schema: 1
        id: enshrouded
        name: Enshrouded
        world:
          folder: savegame
          marker: "*.ksd"
        """;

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
        Files.AddFile($"{World}/world.ksd", 2 * 1024 * 1024);
        Files.AddFile($"{World}/world.ksd-index", 1024 * 1024);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public async Task Backs_up_a_running_server_to_every_destination_and_starts_it_again()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await AddAsync("B2", B2, password: Password);
        await AddAsync("Second SSD", Ssd);
        var paused = await AddAsync("Old disk", new FolderBackupLocation("old"));
        await WithDestinationsAsync(destinations => destinations.PauseAsync(_owner, paused, Cancellation));

        (await BackUpAsync(_owner, server)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        var onSsd = (await SnapshotsAsync(Ssd)).ShouldHaveSingleItem();
        onSsd.Server.ShouldBe(server.Id);
        onSsd.Folder.ShouldBe(World);
        onSsd.Reason.ShouldBe(BackupReason.ByHand);
        Backups.FilesOf(onSsd.Id).Keys.ShouldBe([$"{World}/world.ksd", $"{World}/world.ksd-index"], ignoreOrder: true);
        (await SnapshotsAsync(B2)).ShouldHaveSingleItem().At.ShouldBe(onSsd.At);
        (await SnapshotsAsync(new FolderBackupLocation("old"))).ShouldBeEmpty();
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.ServerBackedUp);
        logged.ActorName.ShouldBe(TestAccounts.OwnerName);
        logged.SubjectName.ShouldBe("Enshrouded");

        // Folders first, as they are quickest.
        logged.Details.ShouldBe("3 MiB to Second SSD and B2");
        (await NewestAsync()).ShouldBe(new Dictionary<ServerId, DateTimeOffset> { [server.Id] = onSsd.At });
    }

    [Fact]
    public async Task Then_each_destination_forgets_the_backups_of_the_server_the_policy_does_not_keep()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await AddAsync("B2", B2, password: Password);
        await AddAsync("Second SSD", Ssd);
        await KeepAsync(new BackupRetention(Last: 2, Daily: 0, Weekly: 0, Monthly: 0));
        Files.AddFile("valheim/data/worlds_local/dedicated.db", 100);
        var other = new ServerId(Guid.NewGuid());
        foreach (var location in new BackupLocation[] { Ssd, B2 })
        {
            var repository = new BackupRepository(location, Password);
            await Backups.BackUpAsync(repository, new BackupRequest(server.Id, World, BackupReason.ByHand, _services.Time.GetUtcNow().AddDays(-2)), Cancellation);
            await Backups.BackUpAsync(repository, new BackupRequest(other, "valheim/data/worlds_local", BackupReason.ByHand, _services.Time.GetUtcNow().AddDays(-2)), Cancellation);
        }

        await Backups.BackUpAsync(new BackupRepository(Ssd, Password), new BackupRequest(server.Id, World, BackupReason.Scheduled, _services.Time.GetUtcNow().AddDays(-1)), Cancellation);

        (await BackUpAsync(_owner, server)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await SnapshotsAsync(Ssd)).Select(backup => (backup.Server, backup.At)).ShouldBe(
            [(server.Id, _services.Time.GetUtcNow()), (server.Id, _services.Time.GetUtcNow().AddDays(-1)), (other, _services.Time.GetUtcNow().AddDays(-2))]);
        (await SnapshotsAsync(B2)).Count.ShouldBe(3);
        (await LatestActivityAsync()).Details.ShouldBe("3 MiB to Second SSD and B2; forgot 1 old backup in Second SSD");
    }

    [Fact]
    public async Task A_destination_that_cannot_forget_does_not_fail_the_backup()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await AddAsync("B2", B2, password: Password);
        await AddAsync("Second SSD", Ssd);
        await KeepAsync(new BackupRetention(Last: 1, Daily: 0, Weekly: 0, Monthly: 0));
        foreach (var location in new BackupLocation[] { Ssd, B2 })
        {
            await Backups.BackUpAsync(new BackupRepository(location, Password), new BackupRequest(server.Id, World, BackupReason.ByHand, _services.Time.GetUtcNow().AddDays(-1)), Cancellation);
        }

        Backups.HoldLock(B2);

        (await BackUpAsync(_owner, server)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        (await SnapshotsAsync(Ssd)).ShouldHaveSingleItem();
        (await SnapshotsAsync(B2)).Count.ShouldBe(2);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.ServerBackedUp);
        logged.Details.ShouldBe(
            $"3 MiB to Second SSD and B2; forgot 1 old backup in Second SSD. {BackupErrors.NotForgotten(B2, "another restic is using the repository.").Message}");
    }

    [Fact]
    public async Task A_server_that_was_off_stays_off()
    {
        var server = await AdoptAsync(ContainerState.Exited);
        await AddAsync("Second SSD", Ssd, password: Password);

        (await BackUpAsync(_owner, server)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await StateOfAsync()).ShouldBe(ContainerState.Exited);
        (await SnapshotsAsync(Ssd)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_destination_that_fails_does_not_keep_the_others_from_their_backup()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await AddAsync("B2", B2, password: Password);
        await AddAsync("Second SSD", Ssd);
        Backups.Disconnect(B2);

        (await BackUpAsync(_owner, server)).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        var failure = _operations.Find(server.Id)!.Failure!;
        failure.Code.ShouldBe(ServerBackupErrors.FailedCode);

        // Friends see the card too, but not the destinations.
        failure.Message.ShouldBe(
            "Backing up to 1 of 2 destinations failed; the others have their backup. It was started again. The owner can see why in the activity log.");
        failure.Details.ShouldBe(
            $"Backing up to B2 failed: {BackupErrors.Unreachable(B2, "it does not answer.").Message} It was backed up to Second SSD. It was started again.");
        (await SnapshotsAsync(Ssd)).ShouldHaveSingleItem();
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.ServerBackupFailed);
        logged.Details.ShouldBe(failure.Details);

        // One destination has it, so it counts as the newest backup.
        (await NewestAsync()).Keys.ShouldBe([server.Id]);
    }

    [Fact]
    public async Task Says_so_when_no_destination_has_its_backup()
    {
        var server = await AdoptAsync(ContainerState.Exited);
        await AddAsync("Second SSD", Ssd, password: Password);
        Backups.Disconnect(Ssd);

        (await BackUpAsync(_owner, server)).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        var failure = _operations.Find(server.Id)!.Failure!;
        failure.Message.ShouldBe("Backing up failed, so no backup was made. The owner can see why in the activity log.");
        failure.Details.ShouldBe(
            $"Backing up to Second SSD failed: {BackupErrors.Unreachable(Ssd, "it does not answer.").Message} No backup was made.");
        (await NewestAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Needs_the_Stop_Restart_permission()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await AddAsync("Second SSD", Ssd, password: Password);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        await GrantAsync(friend, server, ServerPermissions.All & ~ServerPermissions.StopRestart);

        (await BackUpAsync(friend, server)).Error.ShouldBe(ServerBackupErrors.NotAllowed("Enshrouded"));

        await GrantAsync(friend, server, ServerPermissions.StopRestart);
        (await BackUpAsync(friend, server)).Succeeded.ShouldBeTrue();
        await FinishedAsync(server);
        (await LatestActivityAsync()).ActorName.ShouldBe("anna");
    }

    [Fact]
    public async Task Without_a_destination_there_is_nothing_to_back_up_to()
    {
        var server = await AdoptAsync(ContainerState.Running);
        (await HaveDestinationsAsync()).ShouldBeFalse();
        (await BackUpAsync(_owner, server)).Error.ShouldBe(ServerBackupErrors.NoDestinations);

        var added = await AddAsync("Second SSD", Ssd, password: Password);
        (await HaveDestinationsAsync()).ShouldBeTrue();

        await WithDestinationsAsync(destinations => destinations.PauseAsync(_owner, added, Cancellation));
        (await HaveDestinationsAsync()).ShouldBeFalse();
        (await BackUpAsync(_owner, server)).Error.ShouldBe(ServerBackupErrors.NoDestinations);
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task Refuses_a_world_that_is_not_there()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await AddAsync("Second SSD", Ssd, password: Password);
        Files.Remove(World);

        (await BackUpAsync(_owner, server)).Error.ShouldBe(BackupErrors.NoFolder(World));
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task Backs_up_only_while_the_server_runs_or_is_stopped()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await AddAsync("Second SSD", Ssd, password: Password);
        _services.Containers.Remove("enshrouded");
        await Eventually.TrueAsync(() => !_services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("enshrouded"));

        (await BackUpAsync(_owner, server)).Error.ShouldBe(ServerBackupErrors.NotNow("Enshrouded"));
    }

    [Fact]
    public async Task Waits_for_nothing_else_running_on_the_server()
    {
        var server = await AdoptAsync(ContainerState.Running, stopDuration: TimeSpan.FromSeconds(30));
        await AddAsync("Second SSD", Ssd, password: Password);
        await using (var scope = _services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerControl>().StopAsync(_owner, server.Id, Cancellation)).Succeeded.ShouldBeTrue();
        }

        (await BackUpAsync(_owner, server)).Error.ShouldBe(ServerErrors.Busy("Enshrouded", ServerOperation.Stop));
    }

    private async Task<ServerSummary> AdoptAsync(ContainerState state, TimeSpan stopDuration = default)
    {
        _services.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server")
        {
            State = state,
            StopDuration = stopDuration,
        });
        await Eventually.TrueAsync(() => _services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("enshrouded"));

        await using var scope = _services.CreateScope();
        var server = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, "Enshrouded", "enshrouded", Cancellation)).Value;
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(_owner, server.Id, "enshrouded", "enshrouded/data", Cancellation)).Succeeded.ShouldBeTrue();
        return server;
    }

    private async Task<BackupDestinationId> AddAsync(string name, BackupLocation location, string? password = null)
    {
        var added = await WithDestinationsAsync(destinations => destinations.AddAsync(_owner, name, location, password, Cancellation));
        added.Succeeded.ShouldBeTrue(added.Error?.Message);
        return added.Value.Destination.Id;
    }

    private async Task KeepAsync(BackupRetention retention)
    {
        await using var scope = _services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<BackupRetentionPolicy>().SetAsync(_owner, retention, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task<T> WithDestinationsAsync<T>(Func<BackupDestinations, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<BackupDestinations>());
    }

    private async Task GrantAsync(Actor friend, ServerSummary server, ServerPermissions permissions)
    {
        await using var scope = _services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(_owner, friend.UserId!.Value, server.Id, permissions, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task<Result> BackUpAsync(Actor actor, ServerSummary server)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ServerBackups>().BackUpAsync(actor, server.Id, Cancellation);
    }

    private async Task<bool> HaveDestinationsAsync()
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ServerBackups>().HaveDestinationsAsync(Cancellation);
    }

    private async Task<IReadOnlyList<BackupSnapshot>> SnapshotsAsync(BackupLocation location) =>
        (await Backups.ListAsync(new BackupRepository(location, Password), server: null, Cancellation)).Value;

    private Task FinishedAsync(ServerSummary server) => Eventually.TrueAsync(() => _operations.Find(server.Id) is null);

    private async Task<ContainerState> StateOfAsync() =>
        (await _services.Containers.ListAsync(Cancellation)).Single(container => container.Name == "enshrouded").State;

    private Task<IReadOnlyDictionary<ServerId, DateTimeOffset>> NewestAsync() =>
        _services.Provider.GetRequiredService<INewestBackupStore>().ListAsync(Cancellation);

    private async Task<ActivityEntry> LatestActivityAsync() =>
        (await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation))[0];
}

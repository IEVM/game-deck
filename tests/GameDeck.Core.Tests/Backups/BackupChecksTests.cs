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
/// Enshrouded, whose world in enshrouded/data/savegame holds a *.ksd file, with a backup in
/// two destinations, on Monday 2026-12-14, in the 51st week of the year.
/// </summary>
public sealed class BackupChecksTests : IAsyncLifetime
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
    private ServerSummary _server = null!;
    private BackupDestinationId _ssd;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedGameFiles Files => _services.Provider.GetRequiredService<SimulatedGameFiles>();

    private SimulatedBackupStore Backups => _services.Provider.GetRequiredService<SimulatedBackupStore>();

    private BackupCheckRun Run => _services.Provider.GetRequiredService<BackupCheckRun>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync(_key.AddTo);
        _owner = await _services.CreateOwnerAsync();
        await _services.UseCatalogAsync([new CatalogFile("enshrouded.yaml", Enshrouded)]);
        await _services.StartContainerMonitorAsync();
        Files.AddFile($"{World}/world.ksd", 2 * 1024 * 1024);
        _server = await AdoptAsync();
        _ssd = await AddAsync("Second SSD", Ssd, Password);
        await AddAsync("B2", B2, null);
        await BackUpAsync(_services.Time.GetUtcNow().AddHours(-1));
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public async Task Check_now_checks_the_repository_reads_the_newest_backups_and_keeps_that_it_passed()
    {
        (await WithChecksAsync(checks => checks.CheckNowAsync(_owner, _ssd, Cancellation))).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => !Run.IsChecking(_ssd));
        (await WithChecksAsync(checks => checks.ListAsync(_owner, Cancellation))).Value
            .ShouldBe([new BackupCheck(_ssd, _services.Time.GetUtcNow(), null)]);
        (await WithChecksAsync(checks => checks.AnyFailedAsync(_owner, Cancellation))).ShouldBeFalse();
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.BackupChecked);
        logged.ActorName.ShouldBe(TestAccounts.OwnerName);
        logged.SubjectName.ShouldBe("Second SSD");
        logged.Details.ShouldBe("its structure, part 51 of 52 of its data, and the newest backup of Enshrouded");
    }

    [Fact]
    public async Task A_newest_backup_that_is_no_world_fails_the_check_until_one_passes()
    {
        Files.Remove($"{World}/world.ksd");
        Files.AddFile($"{World}/notes.txt", 10);
        await BackUpAsync(_services.Time.GetUtcNow());

        await CheckNowAsync();

        var failed = (await WithChecksAsync(checks => checks.ListAsync(_owner, Cancellation))).Value.ShouldHaveSingleItem();
        failed.Problem.ShouldBe("The newest backup of Enshrouded, of 2026-12-14 12:00:00 UTC, holds no *.ksd, so it is no world of its game.");
        (await WithChecksAsync(checks => checks.AnyFailedAsync(_owner, Cancellation))).ShouldBeTrue();
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.BackupCheckFailed);
        logged.Details.ShouldBe(failed.Problem);

        Files.AddFile($"{World}/world.ksd", 1024);
        _services.Time.Advance(TimeSpan.FromMinutes(5));
        await BackUpAsync(_services.Time.GetUtcNow());
        await CheckNowAsync();

        (await WithChecksAsync(checks => checks.ListAsync(_owner, Cancellation))).Value.ShouldHaveSingleItem().Passed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_damaged_repository_fails_the_check()
    {
        Backups.Damage(Ssd);

        await CheckNowAsync();

        (await WithChecksAsync(checks => checks.ListAsync(_owner, Cancellation))).Value.ShouldHaveSingleItem().Problem
            .ShouldBe(BackupErrors.NotChecked(Ssd, "repository contains errors.").Message);
    }

    [Fact]
    public async Task Is_for_the_owner_only()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "friend");

        (await WithChecksAsync(checks => checks.CheckNowAsync(friend, _ssd, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithChecksAsync(checks => checks.ListAsync(friend, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithChecksAsync(checks => checks.AnyFailedAsync(friend, Cancellation))).ShouldBeFalse();
        (await WithChecksAsync(checks => checks.CheckNowAsync(_owner, BackupDestinationId.New(), Cancellation))).Error.ShouldBe(BackupDestinationErrors.NotFound);
    }

    [Theory]
    [InlineData(2026, 12, 14, 51)]
    [InlineData(2026, 12, 28, 1)]
    [InlineData(2027, 1, 4, 1)]
    [InlineData(2027, 12, 27, 52)]
    public void Reads_the_part_of_the_data_of_the_week(int year, int month, int day, int part) =>
        BackupCheckRun.PartOn(new DateOnly(year, month, day)).ShouldBe(part);

    private async Task CheckNowAsync()
    {
        (await WithChecksAsync(checks => checks.CheckNowAsync(_owner, _ssd, Cancellation))).Succeeded.ShouldBeTrue();
        await Eventually.TrueAsync(() => !Run.IsChecking(_ssd));
    }

    private async Task BackUpAsync(DateTimeOffset at)
    {
        foreach (var location in new BackupLocation[] { Ssd, B2 })
        {
            (await Backups.BackUpAsync(new BackupRepository(location, Password), new BackupRequest(_server.Id, World, BackupReason.ByHand, at), Cancellation)).Succeeded.ShouldBeTrue();
        }
    }

    private async Task<ServerSummary> AdoptAsync()
    {
        _services.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server") { State = ContainerState.Running });
        await Eventually.TrueAsync(() => _services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("enshrouded"));

        await using var scope = _services.CreateScope();
        var server = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, "Enshrouded", "enshrouded", Cancellation)).Value;
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(_owner, server.Id, "enshrouded", "enshrouded/data", Cancellation)).Succeeded.ShouldBeTrue();
        return server;
    }

    private async Task<BackupDestinationId> AddAsync(string name, BackupLocation location, string? password)
    {
        await using var scope = _services.CreateScope();
        var added = await scope.ServiceProvider.GetRequiredService<BackupDestinations>().AddAsync(_owner, name, location, password, Cancellation);
        added.Succeeded.ShouldBeTrue(added.Error?.Message);
        return added.Value.Destination.Id;
    }

    private async Task<T> WithChecksAsync<T>(Func<BackupChecks, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<BackupChecks>());
    }

    private async Task<ActivityEntry> LatestActivityAsync() =>
        (await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(1, Cancellation))[0];
}

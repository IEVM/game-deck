using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Simulation.Backups;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Backups;

/// <summary>
/// On a host whose clock is an hour ahead of UTC, with two destinations and a paused one,
/// in the week of Sunday 2026-12-20.
/// </summary>
public sealed class BackupMaintenanceTests : IAsyncLifetime
{
    private const string Password = "the backup password the owner kept";

    private static FolderBackupLocation Ssd { get; } = new("gamedeck");
    private static B2BackupLocation B2 { get; } = new("homelab-backups", "gamedeck", "0055id", "K005secret");

    private static TimeZoneInfo HostZone { get; } =
        TimeZoneInfo.CreateCustomTimeZone("GameDeck/Test", TimeSpan.FromHours(1), "(UTC+01:00) Test Time", "Test Standard Time");

    // 04:00 on the host's clock.
    private static DateTimeOffset SundayAtFour { get; } = new(2026, 12, 20, 3, 0, 0, TimeSpan.Zero);

    private readonly TestSecretKey _key = new();
    private TestServices _services = null!;
    private Actor _owner = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private BackupMaintenance Maintenance => _services.Provider.GetRequiredService<BackupMaintenance>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync(_key.AddTo);
        _services.Time.SetLocalTimeZone(HostZone);
        _owner = await _services.CreateOwnerAsync();
        await AddAsync("B2", B2, Password);
        await AddAsync("Second SSD", Ssd, null);
        var paused = await AddAsync("Old disk", new FolderBackupLocation("old"), null);
        await WithDestinationsAsync(destinations => destinations.PauseAsync(_owner, paused, Cancellation));
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public async Task Prunes_each_destination_not_paused_once_on_sunday_from_four()
    {
        foreach (var notYet in new[] { SundayAtFour.AddDays(-1), SundayAtFour.AddMinutes(-1) })
        {
            _services.Time.SetUtcNow(notYet);
            await Maintenance.TickAsync(Cancellation);
        }

        (await PrunedAsync()).ShouldBeEmpty();

        _services.Time.SetUtcNow(SundayAtFour);
        await Maintenance.TickAsync(Cancellation);
        _services.Time.Advance(TimeSpan.FromMinutes(1));
        await Maintenance.TickAsync(Cancellation);

        var pruned = await PrunedAsync();
        pruned.Select(entry => (entry.Action, entry.SubjectName, entry.Details)).ShouldBe(
            [(ActivityAction.BackupsPruned, "B2", null), (ActivityAction.BackupsPruned, "Second SSD", null)],
            ignoreOrder: true);
        pruned.ShouldAllBe(entry => entry.ActorName == BackupMaintenance.ActorName && entry.ActorId == null);

        _services.Time.SetUtcNow(SundayAtFour.AddDays(7));
        await Maintenance.TickAsync(Cancellation);

        (await PrunedAsync()).Count.ShouldBe(4);
    }

    [Fact]
    public async Task Checks_each_destination_after_pruning_it()
    {
        _services.Time.SetUtcNow(SundayAtFour);

        await Maintenance.TickAsync(Cancellation);

        var logged = await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, [ActivityAction.BackupChecked, ActivityAction.BackupCheckFailed], Cancellation);
        logged.Select(entry => (entry.Action, entry.SubjectName, entry.ActorName)).ShouldBe(
            [(ActivityAction.BackupChecked, "B2", BackupMaintenance.ActorName), (ActivityAction.BackupChecked, "Second SSD", BackupMaintenance.ActorName)],
            ignoreOrder: true);
        (await _services.Provider.GetRequiredService<IBackupCheckStore>().ListAsync(Cancellation)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Prunes_later_on_the_sunday_if_the_panel_did_not_run_at_four()
    {
        _services.Time.SetUtcNow(SundayAtFour.AddHours(11));

        await Maintenance.TickAsync(Cancellation);

        (await PrunedAsync()).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Says_in_the_activity_log_why_a_destination_could_not_be_pruned()
    {
        _services.Provider.GetRequiredService<SimulatedBackupStore>().HoldLock(B2);
        _services.Time.SetUtcNow(SundayAtFour);

        await Maintenance.TickAsync(Cancellation);

        (await PrunedAsync()).Select(entry => (entry.Action, entry.SubjectName, entry.Details)).ShouldBe(
            [
                (ActivityAction.BackupPruneFailed, "B2", BackupErrors.NotPruned(B2, "another restic is using the repository.").Message),
                (ActivityAction.BackupsPruned, "Second SSD", null),
            ],
            ignoreOrder: true);
    }

    private async Task<BackupDestinationId> AddAsync(string name, BackupLocation location, string? password)
    {
        var added = await WithDestinationsAsync(destinations => destinations.AddAsync(_owner, name, location, password, Cancellation));
        added.Succeeded.ShouldBeTrue(added.Error?.Message);
        return added.Value.Destination.Id;
    }

    private async Task<T> WithDestinationsAsync<T>(Func<BackupDestinations, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<BackupDestinations>());
    }

    private async Task<IReadOnlyList<ActivityEntry>> PrunedAsync() =>
        await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(
            50,
            [ActivityAction.BackupsPruned, ActivityAction.BackupPruneFailed],
            Cancellation);
}

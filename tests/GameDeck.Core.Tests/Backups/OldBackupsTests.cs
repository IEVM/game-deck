using GameDeck.Core.Backups;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Backups;

/// <summary>
/// Which servers' newest backup is old, as of 2026-12-14 12:00 UTC, when the tests start:
/// with the flag at its default of 7 days, a backup 7 days old is not yet, and one a minute
/// older is.
/// </summary>
public sealed class OldBackupsTests : IAsyncLifetime
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly ServerId _minecraft = new(Guid.NewGuid());
    private static readonly WorldCheck _found = new("minecraft", null, "minecraft/data", WorldState.Found);

    private readonly TestSecretKey _key = new();
    private TestServices _services = null!;
    private Actor _owner = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync(_key.AddTo);
        _owner = await _services.CreateOwnerAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public void Flags_a_backup_older_than_the_days_and_a_server_never_backed_up()
    {
        var report = Report(OldBackupFlag.Default, haveDestinations: true, at: _now.AddDays(-7).AddMinutes(-1));

        report.Of(_minecraft, _found).ShouldBe(new OldBackup(_now.AddDays(-7).AddMinutes(-1)));
        Report(OldBackupFlag.Default, haveDestinations: true, at: _now.AddDays(-7)).Of(_minecraft, _found).ShouldBeNull();
        report.Of(new ServerId(Guid.NewGuid()), _found).ShouldBe(new OldBackup(null));
    }

    [Fact]
    public void Flags_nothing_when_off_without_a_destination_or_without_a_world_found()
    {
        var old = _now.AddDays(-30);

        Report(OldBackupFlag.Off, haveDestinations: true, at: old).Of(_minecraft, _found).ShouldBeNull();
        Report(OldBackupFlag.Default, haveDestinations: false, at: old).Of(_minecraft, _found).ShouldBeNull();
        var report = Report(OldBackupFlag.Default, haveDestinations: true, at: old);
        report.Of(_minecraft, _found with { State = WorldState.Missing }).ShouldBeNull();
        report.Of(_minecraft, world: null).ShouldBeNull();
    }

    [Fact]
    public async Task Tells_everyone_signed_in_of_each_servers_newest_backup_with_paused_destinations_counted()
    {
        var server = new Server(ServerId.New(), "Minecraft", "minecraft", _now);
        await _services.Provider.GetRequiredService<IServerStore>().AddAsync(server, Cancellation);
        await _services.Provider.GetRequiredService<INewestBackupStore>().RecordAsync(server.Id, _now.AddDays(-9), Cancellation);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        (await LoadAsync(friend)).Value.HaveDestinations.ShouldBeFalse();

        await using (var scope = _services.CreateScope())
        {
            var destinations = scope.ServiceProvider.GetRequiredService<BackupDestinations>();
            var added = await destinations.AddAsync(_owner, "Second SSD", new FolderBackupLocation("gamedeck"), "a password", Cancellation);
            (await destinations.PauseAsync(_owner, added.Value.Destination.Id, Cancellation)).Succeeded.ShouldBeTrue();
        }

        var report = (await LoadAsync(friend)).Value;

        report.ShouldBe(new OldBackupReport(OldBackupFlag.Default, true, report.Newest, _services.Time.GetUtcNow()));
        report.Newest.ShouldBe(new Dictionary<ServerId, DateTimeOffset> { [server.Id] = _now.AddDays(-9) });
        (await LoadAsync(Actor.Anonymous)).Error.ShouldBe(ServerErrors.NotSignedIn);
    }

    private static OldBackupReport Report(OldBackupFlag flag, bool haveDestinations, DateTimeOffset at) =>
        new(flag, haveDestinations, new Dictionary<ServerId, DateTimeOffset> { [_minecraft] = at }, _now);

    private async Task<Result<OldBackupReport>> LoadAsync(Actor actor)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<OldBackups>().LoadAsync(actor, Cancellation);
    }
}

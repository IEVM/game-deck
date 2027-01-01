using GameDeck.Core.Backups;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

/// <summary>When a server's newest backup is old, and when each server was last backed up.</summary>
public sealed class OldBackupStorageTests : IAsyncLifetime
{
    private TestServices _services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private INewestBackupStore Newest => _services.Provider.GetRequiredService<INewestBackupStore>();

    public async ValueTask InitializeAsync() => _services = await TestServices.StartAsync();

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Keeps_the_one_flag_the_owner_set_last_off_included()
    {
        var store = _services.Provider.GetRequiredService<IOldBackupFlagStore>();
        (await store.FindAsync(Cancellation)).ShouldBeNull();

        await store.SetAsync(new OldBackupFlag(3), Cancellation);
        await store.SetAsync(OldBackupFlag.Off, Cancellation);

        (await store.FindAsync(Cancellation)).ShouldBe(OldBackupFlag.Off);
    }

    [Theory]
    [InlineData(2, 7)]
    [InlineData(1, 0)]
    [InlineData(1, 366)]
    public async Task Database_refuses_a_second_flag_or_days_out_of_range(int id, int days)
    {
        await using var context = _services.CreateDbContext();

        await Should.ThrowAsync<SqliteException>(() => context.Database.ExecuteSqlAsync(
            $"INSERT INTO OldBackupFlag (Id, Days) VALUES ({id}, {days})",
            Cancellation));
    }

    [Fact]
    public async Task Keeps_each_servers_newest_backup_never_an_older_one()
    {
        var minecraft = await AddAsync("minecraft");
        var valheim = await AddAsync("valheim");
        var now = _services.Time.GetUtcNow();

        await Newest.RecordAsync(minecraft, now, Cancellation);
        await Newest.RecordAsync(minecraft, now.AddDays(-1), Cancellation);
        await Newest.RecordAsync(valheim, now.AddHours(-1), Cancellation);
        await Newest.RecordAsync(valheim, now, Cancellation);

        (await Newest.ListAsync(Cancellation)).ShouldBe(new Dictionary<ServerId, DateTimeOffset> { [minecraft] = now, [valheim] = now }, ignoreOrder: true);
    }

    [Fact]
    public async Task Forgets_a_server_that_goes_and_notes_nothing_for_one_that_is_gone()
    {
        var minecraft = await AddAsync("minecraft");
        await Newest.RecordAsync(minecraft, _services.Time.GetUtcNow(), Cancellation);

        await _services.Provider.GetRequiredService<IServerStore>().RemoveAsync(minecraft, Cancellation);
        await Newest.RecordAsync(minecraft, _services.Time.GetUtcNow(), Cancellation);

        (await Newest.ListAsync(Cancellation)).ShouldBeEmpty();
    }

    private async Task<ServerId> AddAsync(string container)
    {
        var server = new Server(ServerId.New(), container, container, _services.Time.GetUtcNow());
        await _services.Provider.GetRequiredService<IServerStore>().AddAsync(server, Cancellation);
        return server.Id;
    }
}

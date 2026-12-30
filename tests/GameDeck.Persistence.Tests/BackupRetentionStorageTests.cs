using GameDeck.Core.Backups;
using GameDeck.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

public sealed class BackupRetentionStorageTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Keeps_the_one_policy_the_owner_set_last()
    {
        await using var services = await TestServices.StartAsync();
        var store = services.Provider.GetRequiredService<IBackupRetentionStore>();

        (await store.FindAsync(Cancellation)).ShouldBeNull();

        await store.SetAsync(new BackupRetention(3, 7, 4, 0), Cancellation);
        await store.SetAsync(new BackupRetention(0, 0, 0, 1000), Cancellation);

        (await store.FindAsync(Cancellation)).ShouldBe(new BackupRetention(0, 0, 0, 1000));
    }

    [Theory]
    [InlineData(2, 10, 14)]
    [InlineData(1, 0, 0)]
    [InlineData(1, -1, 14)]
    [InlineData(1, 1001, 14)]
    public async Task Database_refuses_a_second_policy_or_counts_that_are_not_one(int id, int last, int daily)
    {
        await using var services = await TestServices.StartAsync();
        await using var context = services.CreateDbContext();

        await Should.ThrowAsync<SqliteException>(() => context.Database.ExecuteSqlAsync(
            $"INSERT INTO BackupRetention (Id, Last, Daily, Weekly, Monthly) VALUES ({id}, {last}, {daily}, 0, 0)",
            Cancellation));
    }
}

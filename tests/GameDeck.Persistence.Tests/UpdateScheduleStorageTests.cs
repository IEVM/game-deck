using GameDeck.Core.Updates;
using GameDeck.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

public sealed class UpdateScheduleStorageTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Keeps_the_one_schedule_the_owner_set_last()
    {
        await using var services = await TestServices.StartAsync();
        var store = services.Provider.GetRequiredService<IUpdateScheduleStore>();

        (await store.FindAsync(Cancellation)).ShouldBeNull();

        await store.SetAsync(new UpdateSchedule(true, true, 3), Cancellation);
        await store.SetAsync(new UpdateSchedule(true, false, 23), Cancellation);

        (await store.FindAsync(Cancellation)).ShouldBe(new UpdateSchedule(true, false, 23));
    }

    [Theory]
    [InlineData(2, 4)]
    [InlineData(1, 24)]
    [InlineData(1, -1)]
    public async Task Database_refuses_a_second_schedule_or_an_hour_that_is_not_one(int id, int hour)
    {
        await using var services = await TestServices.StartAsync();
        await using var context = services.CreateDbContext();

        await Should.ThrowAsync<SqliteException>(() => context.Database.ExecuteSqlAsync(
            $"INSERT INTO UpdateSchedule (Id, Checks, Installs, InstallHour) VALUES ({id}, 1, 1, {hour})",
            Cancellation));
    }
}

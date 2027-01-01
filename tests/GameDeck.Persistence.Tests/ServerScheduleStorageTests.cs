using GameDeck.Core.Schedules;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

public sealed class ServerScheduleStorageTests : IAsyncLifetime
{
    private TestServices _services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IServerScheduleStore Store => _services.Provider.GetRequiredService<IServerScheduleStore>();

    public async ValueTask InitializeAsync() => _services = await TestServices.StartAsync();

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Keeps_each_servers_schedule_until_it_is_off()
    {
        var minecraft = await AddAsync("minecraft");
        var valheim = await AddAsync("valheim");
        (await Store.FindAsync(minecraft, Cancellation)).ShouldBe(ServerSchedule.Off);

        await Store.SetAsync(minecraft, new ServerSchedule(4, 6, null), Cancellation);
        await Store.SetAsync(minecraft, new ServerSchedule(3, 12, 5), Cancellation);
        await Store.SetAsync(valheim, new ServerSchedule(null, 24, 6), Cancellation);

        (await Store.FindAsync(minecraft, Cancellation)).ShouldBe(new ServerSchedule(3, 12, 5));
        (await Store.ListAsync(Cancellation)).Count.ShouldBe(2);

        await Store.SetAsync(valheim, ServerSchedule.Off, Cancellation);

        (await Store.ListAsync(Cancellation)).Select(scheduled => scheduled.Server).ShouldBe([minecraft]);
    }

    [Fact]
    public async Task Keeps_the_hour_each_job_last_ran_in_while_the_schedule_is_on()
    {
        var minecraft = await AddAsync("minecraft");
        var valheim = await AddAsync("valheim");
        await Store.SetAsync(minecraft, new ServerSchedule(4, 24, 5, UpdateHour: 3), Cancellation);
        var three = new DateTime(2026, 12, 15, 3, 0, 0);
        var four = three.AddHours(1);
        var five = four.AddHours(1);

        await Store.SetRanAsync(minecraft, ScheduledJob.BackUp, four, Cancellation);
        await Store.SetRanAsync(minecraft, ScheduledJob.Restart, five, Cancellation);
        await Store.SetRanAsync(minecraft, ScheduledJob.Update, three, Cancellation);
        await Store.SetRanAsync(valheim, ScheduledJob.BackUp, four, Cancellation);
        await Store.SetAsync(minecraft, new ServerSchedule(4, 12, 5, UpdateHour: 2), Cancellation);

        (await Store.ListAsync(Cancellation)).ShouldBe([new ScheduledServer(minecraft, new ServerSchedule(4, 12, 5, UpdateHour: 2), four, five, three)]);

        await Store.SetAsync(minecraft, ServerSchedule.Off, Cancellation);
        await Store.SetAsync(minecraft, new ServerSchedule(4, 24, null), Cancellation);

        (await Store.ListAsync(Cancellation)).ShouldHaveSingleItem().LastBackup.ShouldBeNull();
    }

    [Fact]
    public async Task A_schedule_goes_with_its_server()
    {
        var minecraft = await AddAsync("minecraft");
        await Store.SetAsync(minecraft, new ServerSchedule(4, 24, null), Cancellation);

        await _services.Provider.GetRequiredService<IServerStore>().RemoveAsync(minecraft, Cancellation);

        (await Store.ListAsync(Cancellation)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(24, 24, null)]
    [InlineData(4, 8, null)]
    [InlineData(null, 24, -1)]
    public async Task Database_refuses_hours_and_intervals_that_are_not_ones(int? backup, int every, int? restart)
    {
        var minecraft = await AddAsync("minecraft");
        await using var context = _services.CreateDbContext();

        await Should.ThrowAsync<SqliteException>(() => context.Database.ExecuteSqlAsync(
            $"INSERT INTO ServerSchedules (ServerId, BackupHour, BackupEvery, RestartHour) VALUES ({minecraft.Value}, {backup}, {every}, {restart})",
            Cancellation));
    }

    [Fact]
    public async Task Database_refuses_an_update_hour_that_is_not_one()
    {
        var minecraft = await AddAsync("minecraft");
        await using var context = _services.CreateDbContext();

        await Should.ThrowAsync<SqliteException>(() => context.Database.ExecuteSqlAsync(
            $"INSERT INTO ServerSchedules (ServerId, BackupEvery, UpdateHour) VALUES ({minecraft.Value}, 24, 24)",
            Cancellation));
    }

    private async Task<ServerId> AddAsync(string container)
    {
        var server = new Server(ServerId.New(), container, container, _services.Time.GetUtcNow());
        await _services.Provider.GetRequiredService<IServerStore>().AddAsync(server, Cancellation);
        return server.Id;
    }
}

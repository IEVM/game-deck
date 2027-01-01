using GameDeck.Core;
using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Capacity;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

public sealed class MigrationTests
{
    [Fact]
    public async Task Migrations_build_the_schema_the_model_describes()
    {
        await using var services = await TestServices.StartAsync();
        await using var context = services.CreateDbContext();

        var pending = await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken);

        pending.ShouldBeEmpty();
        context.Database.HasPendingModelChanges()
            .ShouldBeFalse("the model changed without a migration; run dotnet ef migrations add");
    }

    [Fact]
    public async Task Limits_set_before_the_baseline_was_measured_become_measured()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var services = await TestServices.StartAsync();
        await using (var context = services.CreateDbContext())
        {
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync("20261218155812_KeepUsageRest", cancellationToken: cancellation);
            await context.Database.ExecuteSqlRawAsync(
                "INSERT INTO CapacityLimits (Id, Baseline, Reserve) VALUES (1, 6442450944, 1073741824)",
                cancellation);
            await migrator.MigrateAsync(cancellationToken: cancellation);
        }

        var limits = await services.Provider.GetRequiredService<ICapacityLimitsStore>().FindAsync(cancellation);

        limits.ShouldBe(new CapacityLimits(BaselineMode.Measured, MemorySize.FromGibibytes(6), MemorySize.FromGibibytes(1)));
    }

    [Fact]
    public async Task Each_servers_newest_backup_comes_from_the_activity_log()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var services = await TestServices.StartAsync();
        var now = services.Time.GetUtcNow();
        var minecraft = new Server(ServerId.New(), "Minecraft", "minecraft", now);
        var valheim = new Server(ServerId.New(), "Valheim", "valheim", now);
        var palworld = new Server(ServerId.New(), "Palworld", "palworld", now);
        await using (var context = services.CreateDbContext())
        {
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync("20270101141158_AddServerScheduleUpdates", cancellationToken: cancellation);
            var servers = services.Provider.GetRequiredService<IServerStore>();
            foreach (var server in new[] { minecraft, valheim, palworld })
            {
                await servers.AddAsync(server, cancellation);
            }

            var activity = services.Provider.GetRequiredService<IActivityLog>();
            foreach (var (daysAgo, action, name, details) in new (int, ActivityAction, string, string?)[]
            {
                (3, ActivityAction.ServerBackedUp, "Minecraft", "2 MiB to Second SSD"),
                (2, ActivityAction.ServerBackedUp, "minecraft", "2 MiB to Second SSD"),
                (1, ActivityAction.ServerBackupFailed, "Minecraft", "Backing up to Second SSD failed"),
                (4, ActivityAction.GameUpdated, "Valheim", "undo point worlds.backup-1; backed up 2 MiB to Second SSD; no files x to delete"),
                (1, ActivityAction.GameUpdated, "Valheim", "undo point worlds.backup-2; no backup, as there is no backup destination"),
                (1, ActivityAction.ServerStarted, "Palworld", null),
                (1, ActivityAction.ServerBackedUp, "Terraria", "1 MiB to Second SSD"),
            })
            {
                await activity.RecordAsync(new ActivityEntry(now.AddDays(-daysAgo), action, null, "owner", name, details), cancellation);
            }

            await migrator.MigrateAsync(cancellationToken: cancellation);
        }

        var newest = await services.Provider.GetRequiredService<INewestBackupStore>().ListAsync(cancellation);

        newest.ShouldBe(new Dictionary<ServerId, DateTimeOffset> { [minecraft.Id] = now.AddDays(-2), [valheim.Id] = now.AddDays(-4) }, ignoreOrder: true);
    }
}

using GameDeck.Core;
using GameDeck.Core.Capacity;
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
}

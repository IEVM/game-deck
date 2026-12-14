using GameDeck.Testing;
using Microsoft.EntityFrameworkCore;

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
}

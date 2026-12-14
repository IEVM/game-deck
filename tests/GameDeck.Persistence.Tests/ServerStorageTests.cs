using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Tests;

/// <summary>The database itself refuses duplicates, whatever the code above it does.</summary>
public sealed class ServerStorageTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Database_refuses_two_servers_with_the_same_name_in_any_case()
    {
        await using var services = await TestServices.StartAsync();
        await using var context = services.CreateDbContext();
        var now = services.Time.GetUtcNow();
        context.Servers.Add(new Server(ServerId.New(), "Minecraft", "mc", now));
        await context.SaveChangesAsync(Cancellation);

        context.Servers.Add(new Server(ServerId.New(), "MINECRAFT", "mc-creative", now));

        var refused = await Should.ThrowAsync<DbUpdateException>(() => context.SaveChangesAsync(Cancellation));
        refused.InnerException!.Message.ShouldContain("UNIQUE constraint failed: Servers.Name");
    }

    [Fact]
    public async Task Database_refuses_adopting_a_container_twice()
    {
        await using var services = await TestServices.StartAsync();
        await using var context = services.CreateDbContext();
        var now = services.Time.GetUtcNow();
        context.Servers.Add(new Server(ServerId.New(), "Minecraft", "mc", now));
        await context.SaveChangesAsync(Cancellation);

        context.Servers.Add(new Server(ServerId.New(), "Creative", "mc", now));

        var refused = await Should.ThrowAsync<DbUpdateException>(() => context.SaveChangesAsync(Cancellation));
        refused.InnerException!.Message.ShouldContain("UNIQUE constraint failed: Servers.ContainerName");
    }

    [Fact]
    public async Task Container_names_differing_only_in_case_are_different_containers()
    {
        await using var services = await TestServices.StartAsync();
        await using var context = services.CreateDbContext();
        var now = services.Time.GetUtcNow();
        context.Servers.Add(new Server(ServerId.New(), "Minecraft", "mc", now));
        context.Servers.Add(new Server(ServerId.New(), "Creative", "MC", now));

        await context.SaveChangesAsync(Cancellation);

        (await context.Servers.CountAsync(Cancellation)).ShouldBe(2);
    }
}

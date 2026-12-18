using GameDeck.Core.Combinations;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

public sealed class CombinationStorageTests : IAsyncLifetime
{
    private TestServices _services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private ICombinationStore Store => _services.Provider.GetRequiredService<ICombinationStore>();

    public async ValueTask InitializeAsync() => _services = await TestServices.StartAsync();

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Keeps_combinations_with_their_servers_listed_by_name()
    {
        var minecraft = await AddServerAsync("minecraft");
        var valheim = await AddServerAsync("valheim");
        var weekend = new Combination(CombinationId.New(), "Weekend", new HashSet<ServerId> { minecraft, valheim });
        var allOff = new Combination(CombinationId.New(), "all off", new HashSet<ServerId>());

        await Store.AddAsync(weekend, Cancellation);
        await Store.AddAsync(allOff, Cancellation);

        var listed = await Store.ListAsync(Cancellation);
        listed.Select(combination => combination.Name).ShouldBe(["all off", "Weekend"]);
        listed[1].Servers.ShouldBe([minecraft, valheim], ignoreOrder: true);
        (await Store.FindAsync(allOff.Id, Cancellation)).ShouldNotBeNull().Servers.ShouldBeEmpty();
        (await Store.FindAsync(CombinationId.New(), Cancellation)).ShouldBeNull();
    }

    [Fact]
    public async Task Replaces_a_combinations_name_and_servers()
    {
        var minecraft = await AddServerAsync("minecraft");
        var valheim = await AddServerAsync("valheim");
        var terraria = await AddServerAsync("terraria");
        var weekend = new Combination(CombinationId.New(), "Weekend", new HashSet<ServerId> { minecraft, valheim });
        await Store.AddAsync(weekend, Cancellation);

        await Store.UpdateAsync(weekend with { Name = "Sunday", Servers = new HashSet<ServerId> { valheim, terraria } }, Cancellation);

        var found = (await Store.FindAsync(weekend.Id, Cancellation)).ShouldNotBeNull();
        found.Name.ShouldBe("Sunday");
        found.Servers.ShouldBe([valheim, terraria], ignoreOrder: true);
    }

    [Fact]
    public async Task Removes_a_combination_and_a_removed_server_leaves_every_combination()
    {
        var minecraft = await AddServerAsync("minecraft");
        var valheim = await AddServerAsync("valheim");
        var weekend = new Combination(CombinationId.New(), "Weekend", new HashSet<ServerId> { minecraft, valheim });
        var sunday = new Combination(CombinationId.New(), "Sunday", new HashSet<ServerId> { valheim });
        await Store.AddAsync(weekend, Cancellation);
        await Store.AddAsync(sunday, Cancellation);

        await _services.Provider.GetRequiredService<IServerStore>().RemoveAsync(valheim, Cancellation);
        await Store.RemoveAsync(sunday.Id, Cancellation);

        (await Store.ListAsync(Cancellation)).ShouldHaveSingleItem().Servers.ShouldBe([minecraft]);
        await using var context = _services.CreateDbContext();
        (await context.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM CombinationServers").SingleAsync(Cancellation)).ShouldBe(1);
    }

    [Fact]
    public async Task Names_are_unique_ignoring_case()
    {
        await Store.AddAsync(new Combination(CombinationId.New(), "Weekend", new HashSet<ServerId>()), Cancellation);

        await Should.ThrowAsync<DbUpdateException>(() =>
            Store.AddAsync(new Combination(CombinationId.New(), "WEEKEND", new HashSet<ServerId>()), Cancellation));
    }

    private async Task<ServerId> AddServerAsync(string containerName)
    {
        var server = new Server(ServerId.New(), containerName, containerName, _services.Time.GetUtcNow());
        await _services.Provider.GetRequiredService<IServerStore>().AddAsync(server, Cancellation);
        return server.Id;
    }
}

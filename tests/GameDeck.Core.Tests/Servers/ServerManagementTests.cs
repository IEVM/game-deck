using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Servers;

public sealed class ServerManagementTests : IAsyncLifetime
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private TestServices _services = null!;
    private Actor _owner = null!;

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _owner = await _services.CreateOwnerAsync();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task The_owner_adopts_a_container_and_everyone_signed_in_sees_it()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        var adopted = await WithAsync(servers => servers.AdoptAsync(_owner, "  Minecraft ", "/mc-server", Cancellation));

        adopted.Value.ShouldBe(adopted.Value with
        {
            Name = "Minecraft",
            ContainerName = "mc-server",
            AdoptedAt = _services.Time.GetUtcNow(),
        });
        (await WithAsync(servers => servers.ListAsync(friend, Cancellation))).Value.ShouldBe([adopted.Value]);

        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.ServerAdopted);
        logged.ActorName.ShouldBe(TestAccounts.OwnerName);
        logged.SubjectName.ShouldBe("Minecraft");
        logged.Details.ShouldBe("container mc-server");
    }

    [Fact]
    public async Task The_list_is_sorted_by_name_ignoring_case()
    {
        await AdoptAsync("valheim", "valheim");
        await AdoptAsync("Enshrouded", "enshrouded");
        await AdoptAsync("minecraft", "mc");

        var listed = await WithAsync(servers => servers.ListAsync(_owner, Cancellation));

        listed.Value.Select(server => server.Name).ShouldBe(["Enshrouded", "minecraft", "valheim"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Two\nlines")]
    public async Task A_server_needs_a_name(string name)
    {
        var adopted = await WithAsync(servers => servers.AdoptAsync(_owner, name, "mc", Cancellation));

        adopted.Error.ShouldBe(ServerErrors.InvalidName);
    }

    [Fact]
    public async Task A_name_has_at_most_64_characters()
    {
        var tooLong = await WithAsync(servers => servers.AdoptAsync(_owner, new string('m', 65), "mc", Cancellation));
        var longest = await WithAsync(servers => servers.AdoptAsync(_owner, new string('m', 64), "mc", Cancellation));

        tooLong.Error.ShouldBe(ServerErrors.InvalidName);
        longest.Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("m")]
    [InlineData("-mc")]
    [InlineData("mc server")]
    [InlineData("mc/server")]
    [InlineData("//mc")]
    public async Task The_container_name_must_be_one_Docker_accepts(string containerName)
    {
        var adopted = await WithAsync(servers => servers.AdoptAsync(_owner, "Minecraft", containerName, Cancellation));

        adopted.Error.ShouldBe(ServerErrors.InvalidContainerName);
    }

    [Fact]
    public async Task Names_are_unique_ignoring_case()
    {
        await AdoptAsync("Minecraft", "mc");

        var adopted = await WithAsync(servers => servers.AdoptAsync(_owner, "MINECRAFT", "mc-creative", Cancellation));

        adopted.Error.ShouldBe(ServerErrors.NameTaken);
    }

    [Fact]
    public async Task A_container_is_adopted_only_once()
    {
        await AdoptAsync("Minecraft", "mc");

        var adopted = await WithAsync(servers => servers.AdoptAsync(_owner, "Creative", "mc", Cancellation));

        adopted.Error!.Code.ShouldBe("servers.container-taken");
        adopted.Error.Message.ShouldBe("This container is already in the panel as Minecraft.");
    }

    [Fact]
    public async Task GameDecks_own_containers_are_not_adopted()
    {
        var monitor = await _services.StartContainerMonitorAsync();
        _services.Containers.Add(new SimulatedContainer("gamedeck-panel-1", "ghcr.io/ievm/game-deck") { State = ContainerState.Running, IsPartOfGameDeck = true });
        await Eventually.TrueAsync(() => monitor.Containers.ContainsKey("gamedeck-panel-1"));

        var adopted = await WithAsync(servers => servers.AdoptAsync(_owner, "Panel", "gamedeck-panel-1", Cancellation));

        adopted.Error.ShouldBe(ServerErrors.PartOfGameDeck("gamedeck-panel-1"));
        (await WithAsync(servers => servers.ListAsync(_owner, Cancellation))).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task Renaming_keeps_the_container_and_records_the_old_name()
    {
        var minecraft = await AdoptAsync("Minecraft", "mc");

        var renamed = await WithAsync(servers => servers.RenameAsync(_owner, minecraft.Id, "Minecraft Survival", Cancellation));

        renamed.Succeeded.ShouldBeTrue();
        (await ListAsync()).ShouldBe([minecraft with { Name = "Minecraft Survival" }]);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.ServerRenamed);
        logged.SubjectName.ShouldBe("Minecraft Survival");
        logged.Details.ShouldBe("was Minecraft");
    }

    [Fact]
    public async Task A_server_can_take_its_own_name_in_another_case_but_not_another_servers()
    {
        var minecraft = await AdoptAsync("minecraft", "mc");
        await AdoptAsync("Valheim", "valheim");

        var recased = await WithAsync(servers => servers.RenameAsync(_owner, minecraft.Id, "Minecraft", Cancellation));
        var taken = await WithAsync(servers => servers.RenameAsync(_owner, minecraft.Id, "valheim", Cancellation));

        recased.Succeeded.ShouldBeTrue();
        taken.Error.ShouldBe(ServerErrors.NameTaken);
        (await ListAsync()).Select(server => server.Name).ShouldBe(["Minecraft", "Valheim"]);
    }

    [Fact]
    public async Task Removing_forgets_the_server_and_records_its_container()
    {
        var minecraft = await AdoptAsync("Minecraft", "mc");

        var removed = await WithAsync(servers => servers.RemoveAsync(_owner, minecraft.Id, Cancellation));

        removed.Succeeded.ShouldBeTrue();
        (await ListAsync()).ShouldBeEmpty();
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.ServerRemoved);
        logged.SubjectName.ShouldBe("Minecraft");
        logged.Details.ShouldBe("container mc");
    }

    [Fact]
    public async Task A_server_that_is_gone_is_reported_as_gone()
    {
        var minecraft = await AdoptAsync("Minecraft", "mc");
        await WithAsync(servers => servers.RemoveAsync(_owner, minecraft.Id, Cancellation));

        (await WithAsync(servers => servers.RenameAsync(_owner, minecraft.Id, "Creative", Cancellation))).Error.ShouldBe(ServerErrors.NotFound);
        (await WithAsync(servers => servers.RemoveAsync(_owner, minecraft.Id, Cancellation))).Error.ShouldBe(ServerErrors.NotFound);
    }

    [Fact]
    public async Task Only_the_owner_changes_the_list()
    {
        var minecraft = await AdoptAsync("Minecraft", "mc");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        foreach (var actor in new[] { friend, Actor.Anonymous })
        {
            (await WithAsync(servers => servers.AdoptAsync(actor, "Valheim", "valheim", Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
            (await WithAsync(servers => servers.RenameAsync(actor, minecraft.Id, "Creative", Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
            (await WithAsync(servers => servers.RemoveAsync(actor, minecraft.Id, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        }

        (await ListAsync()).ShouldBe([minecraft]);
    }

    [Fact]
    public async Task Someone_not_signed_in_or_disabled_does_not_see_the_list()
    {
        await AdoptAsync("Minecraft", "mc");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        await using (var scope = _services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AccountManagement>().DisableAsync(_owner, friend.UserId!.Value, Cancellation);
        }

        (await WithAsync(servers => servers.ListAsync(friend, Cancellation))).Error.ShouldBe(ServerErrors.NotSignedIn);
        (await WithAsync(servers => servers.ListAsync(Actor.Anonymous, Cancellation))).Error.ShouldBe(ServerErrors.NotSignedIn);
    }

    private async Task<ServerSummary> AdoptAsync(string name, string containerName)
    {
        var adopted = await WithAsync(servers => servers.AdoptAsync(_owner, name, containerName, Cancellation));
        return adopted.Value;
    }

    private async Task<IReadOnlyList<ServerSummary>> ListAsync() =>
        (await WithAsync(servers => servers.ListAsync(_owner, Cancellation))).Value;

    private async Task<TResult> WithAsync<TResult>(Func<ServerManagement, Task<TResult>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ServerManagement>());
    }

    private async Task<ActivityEntry> LatestActivityAsync()
    {
        var log = _services.Provider.GetRequiredService<IActivityLog>();
        return (await log.ListRecentAsync(1, Cancellation)).Single();
    }
}

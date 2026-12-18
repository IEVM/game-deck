using GameDeck.Core.Activity;
using GameDeck.Core.Capacity;
using GameDeck.Core.Combinations;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Combinations;

/// <summary>Adding, changing and removing quick combinations; switching has tests of its own.</summary>
public sealed class ServerCombinationsTests : IAsyncLifetime
{
    private TestServices _services = null!;
    private Actor _owner = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _owner = await _services.CreateOwnerAsync();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task The_owner_adds_changes_and_removes_combinations_and_each_is_logged()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var valheim = await AdoptAsync("Valheim");
        var terraria = await AdoptAsync("Terraria");

        var added = await WithAsync(combinations => combinations.AddAsync(_owner, "  Weekend ", [valheim, minecraft, valheim], Cancellation));
        added.Value.Name.ShouldBe("Weekend");
        added.Value.Servers.ShouldBe([minecraft, valheim], ignoreOrder: true);

        var id = added.Value.Id;
        (await WithAsync(combinations => combinations.ChangeAsync(_owner, id, "Weekend", [valheim, minecraft], Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(combinations => combinations.ChangeAsync(_owner, id, "Sunday", [minecraft, terraria], Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(combinations => combinations.AddAsync(_owner, "All off", [], Cancellation))).Succeeded.ShouldBeTrue();

        var listed = (await WithAsync(combinations => combinations.ListAsync(_owner, Cancellation))).Value;
        listed.Select(combination => combination.Name).ShouldBe(["All off", "Sunday"]);
        listed[1].Servers.ShouldBe([minecraft, terraria], ignoreOrder: true);

        (await WithAsync(combinations => combinations.RemoveAsync(_owner, id, Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(combinations => combinations.ListAsync(_owner, Cancellation))).Value.ShouldHaveSingleItem().Name.ShouldBe("All off");

        // The change that changed nothing is not logged.
        (await ActivityAsync()).Select(entry => (entry.Action, entry.SubjectName, entry.Details)).ShouldBe(
        [
            (ActivityAction.CombinationRemoved, "Sunday", null),
            (ActivityAction.CombinationAdded, "All off", "no servers"),
            (ActivityAction.CombinationChanged, "Sunday", "was Weekend; Minecraft, Terraria"),
            (ActivityAction.CombinationAdded, "Weekend", "Minecraft, Valheim"),
        ]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Line\nbreak")]
    public async Task A_combination_needs_a_name(string name)
    {
        (await WithAsync(combinations => combinations.AddAsync(_owner, name, [], Cancellation))).Error.ShouldBe(CombinationErrors.InvalidName);
        (await WithAsync(combinations => combinations.AddAsync(_owner, new string('x', Combination.MaxNameLength + 1), [], Cancellation)))
            .Error.ShouldBe(CombinationErrors.InvalidName);
    }

    [Fact]
    public async Task Names_are_unique_ignoring_case()
    {
        var weekend = (await WithAsync(combinations => combinations.AddAsync(_owner, "Weekend", [], Cancellation))).Value;
        var sunday = (await WithAsync(combinations => combinations.AddAsync(_owner, "Sunday", [], Cancellation))).Value;

        (await WithAsync(combinations => combinations.AddAsync(_owner, "WEEKEND", [], Cancellation))).Error.ShouldBe(CombinationErrors.NameTaken);
        (await WithAsync(combinations => combinations.ChangeAsync(_owner, sunday.Id, "weekend", [], Cancellation))).Error.ShouldBe(CombinationErrors.NameTaken);

        // Its own name, in other letters, is fine.
        (await WithAsync(combinations => combinations.ChangeAsync(_owner, weekend.Id, "WEEKEND", [], Cancellation))).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task Its_servers_must_be_in_the_panel_and_able_to_run_together()
    {
        var valheim = await AdoptAsync("Valheim", group: "Survival");
        var enshrouded = await AdoptAsync("Enshrouded", group: "survival");

        (await WithAsync(combinations => combinations.AddAsync(_owner, "Weekend", [valheim, ServerId.New()], Cancellation)))
            .Error.ShouldBe(CombinationErrors.UnknownServer);
        var clash = await WithAsync(combinations => combinations.AddAsync(_owner, "Weekend", [valheim, enshrouded], Cancellation));
        clash.Error.ShouldBe(CombinationErrors.GroupClash("Enshrouded", "Valheim", "survival"));
        clash.Error!.Message.ShouldBe("Enshrouded and Valheim are both in the exclusive group survival, so they cannot run together. Leave one of them out.");
    }

    [Fact]
    public async Task A_server_that_is_removed_leaves_its_combinations()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var valheim = await AdoptAsync("Valheim");
        await WithAsync(combinations => combinations.AddAsync(_owner, "Weekend", [minecraft, valheim], Cancellation));

        await using (var scope = _services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerManagement>().RemoveAsync(_owner, valheim, Cancellation)).Succeeded.ShouldBeTrue();
        }

        (await WithAsync(combinations => combinations.ListAsync(_owner, Cancellation))).Value.ShouldHaveSingleItem().Servers.ShouldBe([minecraft]);
    }

    [Fact]
    public async Task Everyone_signed_in_sees_the_combinations_and_only_the_owner_changes_them()
    {
        var weekend = (await WithAsync(combinations => combinations.AddAsync(_owner, "Weekend", [], Cancellation))).Value;
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        (await WithAsync(combinations => combinations.ListAsync(friend, Cancellation))).Value.ShouldHaveSingleItem();
        (await WithAsync(combinations => combinations.ListAsync(Actor.Anonymous, Cancellation))).Error.ShouldBe(ServerErrors.NotSignedIn);
        (await WithAsync(combinations => combinations.AddAsync(friend, "Sunday", [], Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(combinations => combinations.ChangeAsync(friend, weekend.Id, "Sunday", [], Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(combinations => combinations.RemoveAsync(friend, weekend.Id, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(combinations => combinations.ChangeAsync(_owner, CombinationId.New(), "Sunday", [], Cancellation))).Error.ShouldBe(CombinationErrors.NotFound);
        (await WithAsync(combinations => combinations.RemoveAsync(_owner, CombinationId.New(), Cancellation))).Error.ShouldBe(CombinationErrors.NotFound);
    }

    private async Task<ServerId> AdoptAsync(string name, string? group = null)
    {
        await using var scope = _services.CreateScope();
        var adopted = await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, name, name.ToLowerInvariant(), Cancellation);
        if (group is not null)
        {
            (await scope.ServiceProvider.GetRequiredService<ServerCapacity>().SetExclusiveGroupAsync(_owner, adopted.Value.Id, group, Cancellation)).Succeeded.ShouldBeTrue();
        }

        return adopted.Value.Id;
    }

    private async Task<T> WithAsync<T>(Func<ServerCombinations, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ServerCombinations>());
    }

    private async Task<IReadOnlyList<ActivityEntry>> ActivityAsync() =>
        [.. (await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation))
            .Where(entry => entry.Action.ToString().StartsWith("Combination", StringComparison.Ordinal))];
}

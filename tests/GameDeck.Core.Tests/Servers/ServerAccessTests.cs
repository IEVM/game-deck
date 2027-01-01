using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Servers;

public sealed class ServerAccessTests : IAsyncLifetime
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
    public async Task A_new_friend_may_start_the_servers_there_are_now_but_not_later_ones()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        await AdoptAsync("Valheim");

        var mine = await WithAsync(access => access.ListMineAsync(friend, Cancellation));

        mine.Value.ShouldBe(new Dictionary<ServerId, ServerPermissions> { [minecraft.Id] = ServerPermissions.Start });
        (await ListForAsync(friend)).ShouldBe(mine.Value);
    }

    [Fact]
    public async Task The_owner_may_do_everything_with_every_server()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var valheim = await AdoptAsync("Valheim");

        var mine = await WithAsync(access => access.ListMineAsync(_owner, Cancellation));

        mine.Value.ShouldBe(new Dictionary<ServerId, ServerPermissions>
        {
            [minecraft.Id] = ServerPermissions.All,
            [valheim.Id] = ServerPermissions.All,
        });
    }

    [Fact]
    public async Task The_owner_changes_what_a_friend_may_do_and_it_is_logged()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        var set = await SetAsync(friend, minecraft, ServerPermissions.Start | ServerPermissions.Logs | ServerPermissions.Files | ServerPermissions.Configure);

        set.Succeeded.ShouldBeTrue();
        (await ListForAsync(friend))[minecraft.Id].ShouldBe(ServerPermissions.Start | ServerPermissions.Logs | ServerPermissions.Files | ServerPermissions.Configure);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.PermissionsChanged);
        logged.ActorName.ShouldBe(TestAccounts.OwnerName);
        logged.SubjectName.ShouldBe("anna");
        logged.Details.ShouldBe("Minecraft: start, logs, files, configure");
    }

    [Fact]
    public async Task Setting_what_is_already_granted_changes_and_logs_nothing()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        var before = await LatestActivityAsync();

        (await SetAsync(friend, minecraft, ServerPermissions.Start)).Succeeded.ShouldBeTrue();

        (await LatestActivityAsync()).Id.ShouldBe(before.Id);
    }

    [Fact]
    public async Task Taking_everything_away_leaves_no_grant()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        await SetAsync(friend, minecraft, ServerPermissions.None);

        (await ListForAsync(friend)).ShouldBeEmpty();
        (await LatestActivityAsync()).Details.ShouldBe("Minecraft: nothing");
    }

    [Fact]
    public async Task A_removed_servers_grants_go_with_it()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        await SetAsync(friend, minecraft, ServerPermissions.All);

        await using (var scope = _services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ServerManagement>().RemoveAsync(_owner, minecraft.Id, Cancellation);
        }

        (await ListForAsync(friend)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Only_the_owner_sees_and_changes_what_friends_may_do()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var (anna, _) = await _services.CreateFriendAsync(_owner, "anna");
        var (ben, _) = await _services.CreateFriendAsync(_owner, "ben");

        foreach (var actor in new[] { ben, Actor.Anonymous })
        {
            (await WithAsync(access => access.ListForFriendAsync(actor, anna.UserId!.Value, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
            (await WithAsync(access => access.SetAsync(actor, anna.UserId!.Value, minecraft.Id, ServerPermissions.All, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        }

        (await WithAsync(access => access.ListMineAsync(Actor.Anonymous, Cancellation))).Error.ShouldBe(ServerErrors.NotSignedIn);
        (await ListForAsync(anna))[minecraft.Id].ShouldBe(ServerPermissions.Start);
    }

    [Fact]
    public async Task Grants_are_for_friends_on_servers_in_the_panel()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        (await SetAsync(_owner, minecraft, ServerPermissions.Start)).Error.ShouldBe(AccountErrors.NotForOwner);
        (await SetAsync(Actor.ForUser(new UserId(Guid.NewGuid())), minecraft, ServerPermissions.Start)).Error.ShouldBe(AccountErrors.NotFound);
        (await SetAsync(friend, new ServerSummary(ServerId.New(), "Gone", "gone", default), ServerPermissions.Start)).Error.ShouldBe(ServerErrors.NotFound);
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => SetAsync(friend, minecraft, ServerPermissions.All + 1));
    }

    private async Task<ServerSummary> AdoptAsync(string name)
    {
        await using var scope = _services.CreateScope();
        var containerName = name.ToLowerInvariant();
        return (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, name, containerName, Cancellation)).Value;
    }

    private Task<Result> SetAsync(Actor friend, ServerSummary server, ServerPermissions permissions) =>
        WithAsync(access => access.SetAsync(_owner, friend.UserId!.Value, server.Id, permissions, Cancellation));

    private async Task<IReadOnlyDictionary<ServerId, ServerPermissions>> ListForAsync(Actor friend) =>
        (await WithAsync(access => access.ListForFriendAsync(_owner, friend.UserId!.Value, Cancellation))).Value;

    private async Task<TResult> WithAsync<TResult>(Func<ServerAccess, Task<TResult>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ServerAccess>());
    }

    private async Task<ActivityEntry> LatestActivityAsync()
    {
        var log = _services.Provider.GetRequiredService<IActivityLog>();
        return (await log.ListRecentAsync(1, Cancellation)).Single();
    }
}

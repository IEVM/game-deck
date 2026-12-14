using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Activity;

public sealed class ActivityHistoryTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_owner_reads_the_log()
    {
        await using var services = await TestServices.StartAsync();
        var owner = await services.CreateOwnerAsync();
        await services.CreateFriendAsync(owner, "anna");

        await using var scope = services.CreateScope();
        var entries = await scope.ServiceProvider.GetRequiredService<ActivityHistory>().ListRecentAsync(owner, 10, Cancellation);

        entries.Value.Select(entry => entry.Action).ShouldBe([ActivityAction.AccountCreated, ActivityAction.OwnerCreated]);
    }

    [Fact]
    public async Task Friends_cannot_read_the_log()
    {
        await using var services = await TestServices.StartAsync();
        var owner = await services.CreateOwnerAsync();
        var (friend, _) = await services.CreateFriendAsync(owner, "anna");

        await using var scope = services.CreateScope();
        var history = scope.ServiceProvider.GetRequiredService<ActivityHistory>();

        (await history.ListRecentAsync(friend, 10, Cancellation)).Error.ShouldBe(AccountErrors.NotAllowed);
        (await history.ListRecentAsync(Actor.Anonymous, 10, Cancellation)).Error.ShouldBe(AccountErrors.NotAllowed);
    }
}

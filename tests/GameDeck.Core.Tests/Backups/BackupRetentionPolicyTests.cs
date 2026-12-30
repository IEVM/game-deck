using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Backups;

public sealed class BackupRetentionPolicyTests : IAsyncLifetime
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
    public async Task Keeps_the_default_until_the_owner_sets_one_and_logs_each_change()
    {
        (await WithAsync(policy => policy.LoadAsync(_owner, Cancellation))).Value.ShouldBe(BackupRetention.Default);

        var fewer = new BackupRetention(Last: 5, Daily: 7, Weekly: 0, Monthly: 6);
        (await WithAsync(policy => policy.SetAsync(_owner, fewer, Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(policy => policy.SetAsync(_owner, fewer, Cancellation))).Succeeded.ShouldBeTrue();

        (await WithAsync(policy => policy.LoadAsync(_owner, Cancellation))).Value.ShouldBe(fewer);
        var logged = await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(10, [ActivityAction.BackupRetentionChanged], Cancellation);
        logged.Select(entry => entry.Details).ShouldBe(["last 5, daily 7, weekly 0, monthly 6"]);
        logged[0].ActorName.ShouldBe(TestAccounts.OwnerName);
    }

    [Fact]
    public async Task Refuses_a_policy_that_keeps_nothing_or_too_much()
    {
        (await WithAsync(policy => policy.SetAsync(_owner, new BackupRetention(0, 0, 0, 0), Cancellation))).Error.ShouldBe(BackupRetentionPolicy.Invalid);
        (await WithAsync(policy => policy.SetAsync(_owner, new BackupRetention(1001, 0, 0, 0), Cancellation))).Error.ShouldBe(BackupRetentionPolicy.Invalid);

        (await WithAsync(policy => policy.LoadAsync(_owner, Cancellation))).Value.ShouldBe(BackupRetention.Default);
    }

    [Fact]
    public async Task Is_for_the_owner_only()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "friend");

        (await WithAsync(policy => policy.LoadAsync(friend, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(policy => policy.SetAsync(friend, new BackupRetention(1, 0, 0, 0), Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(policy => policy.LoadAsync(_owner, Cancellation))).Value.ShouldBe(BackupRetention.Default);
    }

    private async Task<T> WithAsync<T>(Func<BackupRetentionPolicy, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<BackupRetentionPolicy>());
    }
}

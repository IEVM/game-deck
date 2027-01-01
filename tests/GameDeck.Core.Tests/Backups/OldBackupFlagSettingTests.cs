using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Backups;

public sealed class OldBackupFlagSettingTests : IAsyncLifetime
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
    public async Task Flags_after_a_week_until_the_owner_sets_it_and_logs_each_change()
    {
        (await WithAsync(setting => setting.LoadAsync(_owner, Cancellation))).Value.ShouldBe(OldBackupFlag.Default);

        (await WithAsync(setting => setting.SetAsync(_owner, new OldBackupFlag(1), Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(setting => setting.SetAsync(_owner, new OldBackupFlag(1), Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(setting => setting.SetAsync(_owner, OldBackupFlag.Off, Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(setting => setting.SetAsync(_owner, new OldBackupFlag(30), Cancellation))).Succeeded.ShouldBeTrue();

        (await WithAsync(setting => setting.LoadAsync(_owner, Cancellation))).Value.ShouldBe(new OldBackupFlag(30));
        var logged = await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(10, [ActivityAction.OldBackupFlagChanged], Cancellation);
        logged.Select(entry => entry.Details).ShouldBe(["after 30 days", "off", "after 1 day"]);
        logged[0].ActorName.ShouldBe(TestAccounts.OwnerName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(366)]
    public async Task Refuses_days_out_of_range(int days)
    {
        (await WithAsync(setting => setting.SetAsync(_owner, new OldBackupFlag(days), Cancellation))).Error.ShouldBe(OldBackupFlagSetting.Invalid);

        (await WithAsync(setting => setting.LoadAsync(_owner, Cancellation))).Value.ShouldBe(OldBackupFlag.Default);
    }

    [Fact]
    public async Task Is_for_the_owner_only()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "friend");

        (await WithAsync(setting => setting.LoadAsync(friend, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(setting => setting.SetAsync(friend, OldBackupFlag.Off, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(setting => setting.LoadAsync(_owner, Cancellation))).Value.ShouldBe(OldBackupFlag.Default);
    }

    private async Task<T> WithAsync<T>(Func<OldBackupFlagSetting, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<OldBackupFlagSetting>());
    }
}

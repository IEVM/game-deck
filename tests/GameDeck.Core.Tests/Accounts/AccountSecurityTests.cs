using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Accounts;

public sealed class AccountSecurityTests : IAsyncLifetime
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
    public async Task Changing_the_temporary_password_lifts_the_requirement()
    {
        var (friend, temporary) = await _services.CreateFriendAsync(_owner, "anna");

        var changed = await WithAsync(security => security.ChangePasswordAsync(friend, temporary.Password, "my own long password", Cancellation));

        changed.Succeeded.ShouldBeTrue();
        (await _services.FindUserAsync(friend)).MustChangePassword.ShouldBeFalse();
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.PasswordChanged);
    }

    [Fact]
    public async Task A_wrong_current_password_changes_nothing()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        var changed = await WithAsync(security => security.ChangePasswordAsync(friend, "not the password", "my own long password", Cancellation));

        changed.Error!.Code.ShouldBe("accounts.rejected");
        (await _services.FindUserAsync(friend)).MustChangePassword.ShouldBeTrue();
    }

    [Fact]
    public async Task Two_factor_is_enabled_with_a_code_from_the_app_and_yields_recovery_codes()
    {
        var setup = await WithAsync(security => security.GetAuthenticatorSetupAsync(_owner, Cancellation));
        setup.Value.Uri.ShouldStartWith($"otpauth://totp/GameDeck:{TestAccounts.OwnerName}?secret=");

        var code = Totp.Compute(setup.Value.SharedKey, DateTimeOffset.UtcNow);
        var enabled = await WithAsync(security => security.EnableTwoFactorAsync(_owner, code, Cancellation));

        enabled.Value.Count.ShouldBe(10);
        enabled.Value.ShouldAllBe(recoveryCode => !string.IsNullOrWhiteSpace(recoveryCode));
        (await _services.FindUserAsync(_owner)).TwoFactorEnabled.ShouldBeTrue();
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.TwoFactorEnabled);
        (await RedeemAsync(_owner, enabled.Value[0])).ShouldBeTrue();
    }

    [Fact]
    public async Task The_key_stays_the_same_until_two_factor_is_enabled()
    {
        var first = await WithAsync(security => security.GetAuthenticatorSetupAsync(_owner, Cancellation));
        var second = await WithAsync(security => security.GetAuthenticatorSetupAsync(_owner, Cancellation));

        second.Value.SharedKey.ShouldBe(first.Value.SharedKey);
    }

    [Fact]
    public async Task A_wrong_code_does_not_enable_two_factor()
    {
        await WithAsync(security => security.GetAuthenticatorSetupAsync(_owner, Cancellation));

        var enabled = await WithAsync(security => security.EnableTwoFactorAsync(_owner, "000000", Cancellation));

        enabled.Error.ShouldBe(AccountErrors.WrongCode);
        (await _services.FindUserAsync(_owner)).TwoFactorEnabled.ShouldBeFalse();
    }

    [Fact]
    public async Task New_recovery_codes_replace_the_old_ones()
    {
        var setup = await WithAsync(security => security.GetAuthenticatorSetupAsync(_owner, Cancellation));
        var first = await WithAsync(security => security.EnableTwoFactorAsync(_owner, Totp.Compute(setup.Value.SharedKey, DateTimeOffset.UtcNow), Cancellation));

        var second = await WithAsync(security => security.CreateRecoveryCodesAsync(_owner, Cancellation));

        second.Value.Count.ShouldBe(10);
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.RecoveryCodesCreated);
        (await RedeemAsync(_owner, first.Value[0])).ShouldBeFalse();
        (await RedeemAsync(_owner, second.Value[0])).ShouldBeTrue();
    }

    [Fact]
    public async Task The_owner_cannot_turn_two_factor_off()
    {
        var result = await WithAsync(security => security.DisableTwoFactorAsync(_owner, Cancellation));

        result.Error.ShouldBe(AccountErrors.OwnerNeedsTwoFactor);
    }

    [Fact]
    public async Task A_friend_can_turn_two_factor_off_and_gets_a_new_key_next_time()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        var setup = await WithAsync(security => security.GetAuthenticatorSetupAsync(friend, Cancellation));
        await WithAsync(security => security.EnableTwoFactorAsync(friend, Totp.Compute(setup.Value.SharedKey, DateTimeOffset.UtcNow), Cancellation));

        var disabled = await WithAsync(security => security.DisableTwoFactorAsync(friend, Cancellation));

        disabled.Succeeded.ShouldBeTrue();
        (await _services.FindUserAsync(friend)).TwoFactorEnabled.ShouldBeFalse();
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.TwoFactorDisabled);
        (await WithAsync(security => security.GetAuthenticatorSetupAsync(friend, Cancellation))).Value.SharedKey.ShouldNotBe(setup.Value.SharedKey);
    }

    [Fact]
    public async Task A_disabled_account_cannot_change_its_settings()
    {
        var (friend, temporary) = await _services.CreateFriendAsync(_owner, "anna");
        await using (var scope = _services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AccountManagement>().DisableAsync(_owner, friend.UserId!.Value, Cancellation);
        }

        var changed = await WithAsync(security => security.ChangePasswordAsync(friend, temporary.Password, "my own long password", Cancellation));

        changed.Error.ShouldBe(AccountErrors.NotAllowed);
    }

    private async Task<TResult> WithAsync<TResult>(Func<AccountSecurity, Task<TResult>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AccountSecurity>());
    }

    private async Task<bool> RedeemAsync(Actor actor, string recoveryCode)
    {
        await using var scope = _services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await users.FindByIdAsync(actor.UserId.ToString()!);
        return (await users.RedeemTwoFactorRecoveryCodeAsync(user!, recoveryCode)).Succeeded;
    }

    private async Task<ActivityEntry> LatestActivityAsync()
    {
        var log = _services.Provider.GetRequiredService<IActivityLog>();
        return (await log.ListRecentAsync(1, Cancellation)).Single();
    }
}

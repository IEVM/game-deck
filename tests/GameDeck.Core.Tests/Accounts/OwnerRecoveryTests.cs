using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Accounts;

/// <summary>An owner with two-factor authentication, who has lost the app and the recovery codes.</summary>
public sealed class OwnerRecoveryTests : IAsyncLifetime
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private TestServices _services = null!;
    private Actor _owner = null!;
    private IReadOnlyList<string> _recoveryCodes = null!;

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _owner = await _services.CreateOwnerAsync();
        _recoveryCodes = await TurnOnTwoFactorAsync();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task The_owner_gets_a_temporary_password_and_adds_an_authenticator_app_again()
    {
        var lostKey = await AuthenticatorKeyAsync(await _services.FindUserAsync(_owner));

        var reset = await ResetAsync();

        reset.Value.UserName.ShouldBe(TestAccounts.OwnerName);
        var after = await _services.FindUserAsync(_owner);
        (await CheckPasswordAsync(after, reset.Value.Password)).ShouldBeTrue();
        (await CheckPasswordAsync(after, TestAccounts.OwnerPassword)).ShouldBeFalse();
        after.MustChangePassword.ShouldBeTrue();
        after.TwoFactorEnabled.ShouldBeFalse();
        (await AuthenticatorKeyAsync(after)).ShouldNotBe(lostKey);

        // Two-factor on again, the old recovery codes are gone.
        await TurnOnTwoFactorAsync();
        (await RedeemAsync(_recoveryCodes[0])).ShouldBeFalse();
    }

    [Fact]
    public async Task Unlocks_the_owner_and_ends_their_sessions()
    {
        await LockOutAsync();
        var before = await _services.FindUserAsync(_owner);

        await ResetAsync();

        var after = await _services.FindUserAsync(_owner);
        after.LockoutEnd.ShouldBeNull();
        after.AccessFailedCount.ShouldBe(0);
        after.SecurityStamp.ShouldNotBe(before.SecurityStamp);
    }

    [Fact]
    public async Task Is_recorded_as_done_on_the_host_and_leaves_friends_alone()
    {
        var (friend, password) = await _services.CreateFriendAsync(_owner, "anna");
        var friendBefore = await _services.FindUserAsync(friend);

        await ResetAsync();

        var entry = (await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(1, Cancellation)).Single();
        entry.Action.ShouldBe(ActivityAction.OwnerReset);
        entry.ActorId.ShouldBeNull();
        entry.ActorName.ShouldBe(OwnerRecovery.ActorName);
        entry.SubjectName.ShouldBe(TestAccounts.OwnerName);
        entry.OccurredAt.ShouldBe(_services.Time.GetUtcNow());

        var friendAfter = await _services.FindUserAsync(friend);
        friendAfter.SecurityStamp.ShouldBe(friendBefore.SecurityStamp);
        (await CheckPasswordAsync(friendAfter, password.Password)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_panel_without_an_owner_has_nothing_to_reset()
    {
        await using var fresh = await TestServices.StartAsync();
        await using var scope = fresh.CreateScope();

        var reset = await scope.ServiceProvider.GetRequiredService<OwnerRecovery>().ResetAsync(Cancellation);

        reset.Error.ShouldBe(AccountErrors.NoOwner);
        (await fresh.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(1, Cancellation)).ShouldBeEmpty();
    }

    private async Task<Result<TemporaryPassword>> ResetAsync()
    {
        await using var scope = _services.CreateScope();
        var reset = await scope.ServiceProvider.GetRequiredService<OwnerRecovery>().ResetAsync(Cancellation);
        reset.Error.ShouldBeNull();
        return reset;
    }

    private async Task<IReadOnlyList<string>> TurnOnTwoFactorAsync()
    {
        await using var scope = _services.CreateScope();
        var security = scope.ServiceProvider.GetRequiredService<AccountSecurity>();
        var setup = await security.GetAuthenticatorSetupAsync(_owner, Cancellation);
        var enabled = await security.EnableTwoFactorAsync(_owner, Totp.Compute(setup.Value.SharedKey, DateTimeOffset.UtcNow), Cancellation);
        enabled.Error.ShouldBeNull();
        return enabled.Value;
    }

    private async Task<bool> CheckPasswordAsync(User user, string password)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<UserManager<User>>().CheckPasswordAsync(user, password);
    }

    private async Task<string?> AuthenticatorKeyAsync(User user)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<UserManager<User>>().GetAuthenticatorKeyAsync(user);
    }

    private async Task<bool> RedeemAsync(string recoveryCode)
    {
        await using var scope = _services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await users.FindByIdAsync(_owner.UserId.ToString()!);
        return (await users.RedeemTwoFactorRecoveryCodeAsync(user!, recoveryCode)).Succeeded;
    }

    private async Task LockOutAsync()
    {
        await using var scope = _services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await users.FindByIdAsync(_owner.UserId.ToString()!);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await users.AccessFailedAsync(user!);
        }

        (await users.IsLockedOutAsync(user!)).ShouldBeTrue();
    }
}

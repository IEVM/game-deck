using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Accounts;

public sealed class AccountManagementTests : IAsyncLifetime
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
    public async Task Owner_creates_a_friend_with_a_temporary_password()
    {
        var (friend, password) = await _services.CreateFriendAsync(_owner, "anna");

        var user = await _services.FindUserAsync(friend);
        user.Role.ShouldBe(AccountRole.Friend);
        user.MustChangePassword.ShouldBeTrue();
        (await CheckPasswordAsync(user, password.Password)).ShouldBeTrue();

        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.AccountCreated);
        logged.ActorName.ShouldBe(TestAccounts.OwnerName);
        logged.SubjectName.ShouldBe("anna");
    }

    [Fact]
    public async Task A_taken_name_is_refused()
    {
        await _services.CreateFriendAsync(_owner, "anna");

        var second = await WithAsync(management => management.CreateFriendAsync(_owner, "ANNA", Cancellation));

        second.Error!.Code.ShouldBe("accounts.rejected");
        second.Error.Message.ShouldContain("already taken");
    }

    [Fact]
    public async Task Friends_cannot_manage_accounts()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        (await WithAsync(management => management.ListAsync(friend, Cancellation))).Error.ShouldBe(AccountErrors.NotAllowed);
        (await WithAsync(management => management.CreateFriendAsync(friend, "bob", Cancellation))).Error.ShouldBe(AccountErrors.NotAllowed);
        (await WithAsync(management => management.DisableAsync(friend, friend.UserId!.Value, Cancellation))).Error.ShouldBe(AccountErrors.NotAllowed);
    }

    [Fact]
    public async Task Someone_not_signed_in_cannot_manage_accounts()
    {
        var result = await WithAsync(management => management.ListAsync(Actor.Anonymous, Cancellation));

        result.Error.ShouldBe(AccountErrors.NotAllowed);
    }

    [Fact]
    public async Task Owner_lists_every_account()
    {
        await _services.CreateFriendAsync(_owner, "anna");

        var accounts = await WithAsync(management => management.ListAsync(_owner, Cancellation));

        accounts.Value.Select(account => account.UserName).ShouldBe([TestAccounts.OwnerName, "anna"]);
    }

    [Fact]
    public async Task Resetting_a_password_replaces_it_unlocks_the_account_and_ends_sessions()
    {
        var (friend, oldPassword) = await _services.CreateFriendAsync(_owner, "anna");
        var before = await _services.FindUserAsync(friend);
        await LockOutAsync(friend);

        var reset = await WithAsync(management => management.ResetPasswordAsync(_owner, friend.UserId!.Value, Cancellation));

        reset.Succeeded.ShouldBeTrue();
        var after = await _services.FindUserAsync(friend);
        (await CheckPasswordAsync(after, reset.Value.Password)).ShouldBeTrue();
        (await CheckPasswordAsync(after, oldPassword.Password)).ShouldBeFalse();
        after.MustChangePassword.ShouldBeTrue();
        after.LockoutEnd.ShouldBeNull();
        after.SecurityStamp.ShouldNotBe(before.SecurityStamp);
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.PasswordReset);
    }

    [Fact]
    public async Task Disabling_stops_sign_in_and_ends_sessions_until_enabled_again()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        var before = await _services.FindUserAsync(friend);

        (await WithAsync(management => management.DisableAsync(_owner, friend.UserId!.Value, Cancellation))).Succeeded.ShouldBeTrue();

        var disabled = await _services.FindUserAsync(friend);
        disabled.DisabledAt.ShouldBe(_services.Time.GetUtcNow());
        disabled.SecurityStamp.ShouldNotBe(before.SecurityStamp);
        (await MaySignInAsync(disabled)).ShouldBeFalse();
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.AccountDisabled);

        (await WithAsync(management => management.EnableAsync(_owner, friend.UserId!.Value, Cancellation))).Succeeded.ShouldBeTrue();

        var enabled = await _services.FindUserAsync(friend);
        enabled.IsDisabled.ShouldBeFalse();
        (await MaySignInAsync(enabled)).ShouldBeTrue();
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.AccountEnabled);
    }

    [Fact]
    public async Task The_owner_account_cannot_be_reset_or_disabled_here()
    {
        var ownerId = _owner.UserId!.Value;

        (await WithAsync(management => management.ResetPasswordAsync(_owner, ownerId, Cancellation))).Error.ShouldBe(AccountErrors.NotForOwner);
        (await WithAsync(management => management.DisableAsync(_owner, ownerId, Cancellation))).Error.ShouldBe(AccountErrors.NotForOwner);
    }

    [Fact]
    public async Task An_unknown_account_is_reported_as_gone()
    {
        var unknown = new UserId(Guid.CreateVersion7());

        var result = await WithAsync(management => management.DisableAsync(_owner, unknown, Cancellation));

        result.Error.ShouldBe(AccountErrors.NotFound);
    }

    private async Task<TResult> WithAsync<TResult>(Func<AccountManagement, Task<TResult>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AccountManagement>());
    }

    private async Task<bool> CheckPasswordAsync(User user, string password)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<UserManager<User>>().CheckPasswordAsync(user, password);
    }

    /// <summary>Asks Identity's own sign-in rule, which consults the account confirmation.</summary>
    private async Task<bool> MaySignInAsync(User user)
    {
        await using var scope = _services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var confirmation = scope.ServiceProvider.GetRequiredService<IUserConfirmation<User>>();
        return await confirmation.IsConfirmedAsync(users, user);
    }

    private async Task LockOutAsync(Actor actor)
    {
        await using var scope = _services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = await users.FindByIdAsync(actor.UserId.ToString()!);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await users.AccessFailedAsync(user!);
        }

        (await users.IsLockedOutAsync(user!)).ShouldBeTrue();
    }

    private async Task<ActivityEntry> LatestActivityAsync()
    {
        var log = _services.Provider.GetRequiredService<IActivityLog>();
        return (await log.ListRecentAsync(1, Cancellation)).Single();
    }
}

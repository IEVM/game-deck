using GameDeck.Core.Activity;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Accounts;

/// <summary>The owner's work on other people's accounts.</summary>
public sealed class AccountManagement(
    UserManager<User> users,
    IAccountDirectory directory,
    IActivityLog activity,
    TimeProvider time)
{
    public async Task<Result<IReadOnlyList<AccountSummary>>> ListAsync(
        Actor actor,
        CancellationToken cancellationToken = default)
    {
        var owner = await FindOwnerAsync(actor);
        if (!owner.Succeeded)
        {
            return owner.Error;
        }

        return Result.Success<IReadOnlyList<AccountSummary>>(await directory.ListAsync(cancellationToken));
    }

    /// <summary>
    /// Creates an account for a friend with a temporary password, which the owner passes
    /// on and the friend replaces when first signing in.
    /// </summary>
    public async Task<Result<TemporaryPassword>> CreateFriendAsync(
        Actor actor,
        string userName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userName);

        var owner = await FindOwnerAsync(actor);
        if (!owner.Succeeded)
        {
            return owner.Error;
        }

        var now = time.GetUtcNow();
        var friend = new User(userName.Trim(), AccountRole.Friend, now) { MustChangePassword = true };
        var password = TemporaryPassword.For(friend.UserName!);
        var created = await users.CreateAsync(friend, password.Password);
        if (!created.Succeeded)
        {
            return created.ToError();
        }

        await RecordAsync(ActivityAction.AccountCreated, owner.Value, friend, now, cancellationToken);
        return password;
    }

    /// <summary>
    /// Replaces a friend's password with a temporary one, unlocks the account and ends
    /// the friend's sessions.
    /// </summary>
    public async Task<Result<TemporaryPassword>> ResetPasswordAsync(
        Actor actor,
        UserId friendId,
        CancellationToken cancellationToken = default)
    {
        var accounts = await FindOwnerAndFriendAsync(actor, friendId);
        if (!accounts.Succeeded)
        {
            return accounts.Error;
        }

        var (owner, friend) = accounts.Value;
        var password = TemporaryPassword.For(friend.UserName!);

        // One save for everything, so a failure cannot leave the account without a password.
        friend.PasswordHash = users.PasswordHasher.HashPassword(friend, password.Password);
        friend.MustChangePassword = true;
        friend.AccessFailedCount = 0;
        friend.LockoutEnd = null;
        var updated = await users.UpdateSecurityStampAsync(friend);
        if (!updated.Succeeded)
        {
            return updated.ToError();
        }

        await RecordAsync(ActivityAction.PasswordReset, owner, friend, time.GetUtcNow(), cancellationToken);
        return password;
    }

    /// <summary>Stops a friend from signing in, and ends their sessions within a minute.</summary>
    public async Task<Result> DisableAsync(Actor actor, UserId friendId, CancellationToken cancellationToken = default)
    {
        var accounts = await FindOwnerAndFriendAsync(actor, friendId);
        if (!accounts.Succeeded)
        {
            return accounts.Error;
        }

        var (owner, friend) = accounts.Value;
        var now = time.GetUtcNow();
        friend.Disable(now);

        // A new security stamp invalidates the friend's sign-in cookies.
        var updated = await users.UpdateSecurityStampAsync(friend);
        if (!updated.Succeeded)
        {
            return updated.ToError();
        }

        await RecordAsync(ActivityAction.AccountDisabled, owner, friend, now, cancellationToken);
        return Result.Success();
    }

    public async Task<Result> EnableAsync(Actor actor, UserId friendId, CancellationToken cancellationToken = default)
    {
        var accounts = await FindOwnerAndFriendAsync(actor, friendId);
        if (!accounts.Succeeded)
        {
            return accounts.Error;
        }

        var (owner, friend) = accounts.Value;
        friend.Enable();
        var updated = await users.UpdateAsync(friend);
        if (!updated.Succeeded)
        {
            return updated.ToError();
        }

        await RecordAsync(ActivityAction.AccountEnabled, owner, friend, time.GetUtcNow(), cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// Looks the actor up instead of trusting what the sign-in cookie said, so a change
    /// of role or a disabled account counts at once.
    /// </summary>
    private async Task<Result<User>> FindOwnerAsync(Actor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.UserId is not { } id)
        {
            return AccountErrors.NotAllowed;
        }

        var user = await users.FindByIdAsync(id.ToString());
        return user is { IsOwner: true, IsDisabled: false } ? user : AccountErrors.NotAllowed;
    }

    private async Task<Result<(User Owner, User Friend)>> FindOwnerAndFriendAsync(Actor actor, UserId friendId)
    {
        var owner = await FindOwnerAsync(actor);
        if (!owner.Succeeded)
        {
            return owner.Error;
        }

        var friend = await users.FindByIdAsync(friendId.ToString());
        if (friend is null)
        {
            return AccountErrors.NotFound;
        }

        if (friend.IsOwner)
        {
            return AccountErrors.NotForOwner;
        }

        return (owner.Value, friend);
    }

    private Task RecordAsync(
        ActivityAction action,
        User owner,
        User friend,
        DateTimeOffset at,
        CancellationToken cancellationToken) =>
        activity.RecordAsync(
            new ActivityEntry(at, action, owner.UserId, owner.UserName, friend.UserName),
            cancellationToken);
}

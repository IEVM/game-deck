using GameDeck.Core.Activity;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Accounts;

/// <summary>
/// Lets an owner back in who has lost both their password and their recovery codes. With
/// no e-mail, nobody else can reset the owner, so this is done on the host, through the
/// panel's command line (<c>--reset-owner</c>), and never through its pages: having the
/// host is what allows it, and there is no actor to check.
/// </summary>
public sealed class OwnerRecovery(
    UserManager<User> users,
    IAccountDirectory directory,
    IActivityLog activity,
    TimeProvider time)
{
    /// <summary>The name the activity log gives whoever reset the owner.</summary>
    public const string ActorName = "Host";

    /// <summary>
    /// Gives the owner a temporary password to replace when signing in, and turns off
    /// two-factor authentication with a new key, so the lost app's codes no longer work;
    /// the panel asks the owner to add an app again before anything else, which replaces
    /// the old recovery codes. Unlocks the account and ends the owner's sessions.
    /// </summary>
    public async Task<Result<TemporaryPassword>> ResetAsync(CancellationToken cancellationToken = default)
    {
        if (await directory.FindOwnerAsync(cancellationToken) is not { } ownerId
            || await users.FindByIdAsync(ownerId.ToString()) is not { } owner)
        {
            return AccountErrors.NoOwner;
        }

        var password = TemporaryPassword.For(owner.UserName!);
        owner.PasswordHash = users.PasswordHasher.HashPassword(owner, password.Password);
        owner.MustChangePassword = true;
        owner.AccessFailedCount = 0;
        owner.LockoutEnd = null;
        owner.TwoFactorEnabled = false;

        // Saves all of it with the new key, and a new security stamp, which ends the
        // owner's sessions.
        var reset = await users.ResetAuthenticatorKeyAsync(owner);
        if (!reset.Succeeded)
        {
            return reset.ToError();
        }

        await activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), ActivityAction.OwnerReset, null, ActorName, owner.UserName),
            cancellationToken);
        return password;
    }
}

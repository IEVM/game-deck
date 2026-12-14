using GameDeck.Core.Activity;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Accounts;

/// <summary>Creates the owner account on a fresh panel.</summary>
public sealed class OwnerSetup(
    UserManager<User> users,
    IAccountDirectory directory,
    IActivityLog activity,
    SetupCode setupCode,
    TimeProvider time)
{
    public async Task<bool> IsPendingAsync(CancellationToken cancellationToken = default) =>
        !await directory.OwnerExistsAsync(cancellationToken);

    /// <summary>
    /// Creates the owner, if none exists yet and the setup code from the log is given.
    /// The owner signs in with the password afterwards and has to add two-factor
    /// authentication before anything else.
    /// </summary>
    public async Task<Result> CreateOwnerAsync(
        string setupCodeFromLog,
        string userName,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userName);
        ArgumentNullException.ThrowIfNull(password);

        if (await directory.OwnerExistsAsync(cancellationToken))
        {
            return AccountErrors.OwnerAlreadyExists;
        }

        if (!setupCode.Matches(setupCodeFromLog))
        {
            return AccountErrors.WrongSetupCode;
        }

        var now = time.GetUtcNow();
        var owner = new User(userName.Trim(), AccountRole.Owner, now);
        var created = await users.CreateAsync(owner, password);
        if (!created.Succeeded)
        {
            return created.ToError();
        }

        await activity.RecordAsync(
            new ActivityEntry(now, ActivityAction.OwnerCreated, owner.UserId, owner.UserName),
            cancellationToken);
        return Result.Success();
    }
}

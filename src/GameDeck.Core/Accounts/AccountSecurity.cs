using System.Globalization;
using System.Text;
using GameDeck.Core.Activity;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Accounts;

/// <summary>What every user does with their own account: password and two-factor authentication.</summary>
public sealed class AccountSecurity(
    UserManager<User> users,
    IActivityLog activity,
    TimeProvider time)
{
    private const string Issuer = "GameDeck";
    private const int RecoveryCodeCount = 10;

    public async Task<Result> ChangePasswordAsync(
        Actor actor,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentPassword);
        ArgumentNullException.ThrowIfNull(newPassword);

        var found = await FindActingUserAsync(actor);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var user = found.Value;
        user.MustChangePassword = false;
        var changed = await users.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!changed.Succeeded)
        {
            // The flag was only changed on the loaded copy; put it back so a later save
            // in the same scope cannot store it.
            user.MustChangePassword = true;
            return changed.ToError();
        }

        await RecordAsync(ActivityAction.PasswordChanged, user, cancellationToken);
        return Result.Success();
    }

    /// <summary>The secret for an authenticator app, created on first use.</summary>
    public async Task<Result<AuthenticatorSetup>> GetAuthenticatorSetupAsync(
        Actor actor,
        CancellationToken cancellationToken = default)
    {
        var found = await FindActingUserAsync(actor);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var user = found.Value;
        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await users.ResetAuthenticatorKeyAsync(user);
            key = await users.GetAuthenticatorKeyAsync(user);
        }

        return new AuthenticatorSetup(Group(key!), AuthenticatorUri(user.UserName!, key!));
    }

    /// <summary>
    /// Turns two-factor authentication on once the user proved their app works, and
    /// returns their recovery codes, which are shown once.
    /// </summary>
    public async Task<Result<IReadOnlyList<string>>> EnableTwoFactorAsync(
        Actor actor,
        string code,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(code);

        var found = await FindActingUserAsync(actor);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var user = found.Value;
        var normalized = code.Replace(" ", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        var valid = await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, normalized);
        if (!valid)
        {
            return AccountErrors.WrongCode;
        }

        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        await RecordAsync(ActivityAction.TwoFactorEnabled, user, cancellationToken);
        return Result.Success<IReadOnlyList<string>>([.. codes!]);
    }

    /// <summary>Replaces the recovery codes, for example after some were used up.</summary>
    public async Task<Result<IReadOnlyList<string>>> CreateRecoveryCodesAsync(
        Actor actor,
        CancellationToken cancellationToken = default)
    {
        var found = await FindActingUserAsync(actor);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var user = found.Value;
        if (!user.TwoFactorEnabled)
        {
            return AccountErrors.Rejected("Turn on two-factor authentication first.");
        }

        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        await RecordAsync(ActivityAction.RecoveryCodesCreated, user, cancellationToken);
        return Result.Success<IReadOnlyList<string>>([.. codes!]);
    }

    /// <summary>Turns two-factor authentication off; friends only, the owner always needs it.</summary>
    public async Task<Result> DisableTwoFactorAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        var found = await FindActingUserAsync(actor);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var user = found.Value;
        if (user.IsOwner)
        {
            return AccountErrors.OwnerNeedsTwoFactor;
        }

        await users.SetTwoFactorEnabledAsync(user, false);
        await users.ResetAuthenticatorKeyAsync(user);
        await RecordAsync(ActivityAction.TwoFactorDisabled, user, cancellationToken);
        return Result.Success();
    }

    private async Task<Result<User>> FindActingUserAsync(Actor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.UserId is not { } id)
        {
            return AccountErrors.NotAllowed;
        }

        var user = await users.FindByIdAsync(id.ToString());
        return user is { IsDisabled: false } ? user : AccountErrors.NotAllowed;
    }

    private Task RecordAsync(ActivityAction action, User user, CancellationToken cancellationToken) =>
        activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), action, user.UserId, user.UserName),
            cancellationToken);

    private static string Group(string key)
    {
        var grouped = new StringBuilder();
        for (var i = 0; i < key.Length; i += 4)
        {
            if (i > 0)
            {
                grouped.Append(' ');
            }

            grouped.Append(key.AsSpan(i, Math.Min(4, key.Length - i)));
        }

        return grouped.ToString().ToLowerInvariant();
    }

    private static string AuthenticatorUri(string userName, string key) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"otpauth://totp/{Uri.EscapeDataString(Issuer)}:{Uri.EscapeDataString(userName)}?secret={key}&issuer={Uri.EscapeDataString(Issuer)}&digits=6");
}

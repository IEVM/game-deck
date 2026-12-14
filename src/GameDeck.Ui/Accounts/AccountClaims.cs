using System.Security.Claims;
using GameDeck.Core;
using GameDeck.Core.Accounts;

namespace GameDeck.Ui.Accounts;

/// <summary>What GameDeck adds to the sign-in cookie, and how to read it back.</summary>
public static class AccountClaims
{
    /// <summary><see cref="AccountRole"/> of the account.</summary>
    public const string Role = "gamedeck:role";

    /// <summary>
    /// Present while the account still has to finish a step before using the panel; the
    /// value is the step, <see cref="PendingPassword"/> or <see cref="PendingTwoFactor"/>.
    /// </summary>
    public const string PendingSetup = "gamedeck:pending-setup";

    public const string PendingPassword = "password";

    public const string PendingTwoFactor = "two-factor";

    /// <summary>The step a user still has to finish, or null when there is none.</summary>
    public static string? PendingStep(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (user.MustChangePassword)
        {
            return PendingPassword;
        }

        return user.IsOwner && !user.TwoFactorEnabled ? PendingTwoFactor : null;
    }

    /// <summary>The page where a pending step is done.</summary>
    public static string PageFor(string pendingStep) => pendingStep switch
    {
        PendingPassword => AccountPaths.ChangePassword,
        PendingTwoFactor => AccountPaths.TwoFactor,
        _ => throw new ArgumentOutOfRangeException(nameof(pendingStep), pendingStep, "Unknown setup step."),
    };

    /// <summary>The actor for use cases; anonymous when nobody is signed in.</summary>
    public static Actor ToActor(this ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var id = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return principal.Identity?.IsAuthenticated == true && Guid.TryParse(id, out var userId)
            ? Actor.ForUser(new UserId(userId))
            : Actor.Anonymous;
    }

    public static bool IsOwner(this ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return principal.HasClaim(Role, nameof(AccountRole.Owner));
    }
}

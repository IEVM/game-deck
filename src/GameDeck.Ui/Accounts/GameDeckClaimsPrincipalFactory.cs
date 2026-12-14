using System.Security.Claims;
using GameDeck.Core.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace GameDeck.Ui.Accounts;

/// <summary>
/// Adds the role and any unfinished setup step to the sign-in cookie, so pages can be
/// authorized without a database query. The cookie is rebuilt after each change and
/// checked against the database every minute.
/// </summary>
internal sealed class GameDeckClaimsPrincipalFactory(UserManager<User> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<User>(users, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(User user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(AccountClaims.Role, user.Role.ToString()));

        if (AccountClaims.PendingStep(user) is { } step)
        {
            identity.AddClaim(new Claim(AccountClaims.PendingSetup, step));
        }

        return identity;
    }
}

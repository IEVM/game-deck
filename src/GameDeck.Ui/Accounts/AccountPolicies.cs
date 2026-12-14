using Microsoft.AspNetCore.Authorization;

namespace GameDeck.Ui.Accounts;

/// <summary>
/// Who may open which page. Every page needs <see cref="Ready"/> unless it says
/// otherwise; actions are checked again in the Core use cases.
/// </summary>
public static class AccountPolicies
{
    /// <summary>Signed in, even with setup steps left: for the pages that finish them.</summary>
    public const string SignedIn = "SignedIn";

    /// <summary>Signed in with every setup step done. The default for every page.</summary>
    public const string Ready = "Ready";

    /// <summary>The owner, with every setup step done.</summary>
    public const string Owner = "Owner";

    internal static void Add(AuthorizationOptions options)
    {
        var signedIn = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        var ready = new AuthorizationPolicyBuilder()
            .Combine(signedIn)
            .RequireAssertion(context => !context.User.HasClaim(claim => claim.Type == AccountClaims.PendingSetup))
            .Build();

        options.AddPolicy(SignedIn, signedIn);
        options.AddPolicy(Ready, ready);
        options.AddPolicy(Owner, new AuthorizationPolicyBuilder().Combine(ready).RequireClaim(AccountClaims.Role, "Owner").Build());

        // [Authorize] without a policy, and endpoints with no attribute at all.
        options.DefaultPolicy = ready;
        options.FallbackPolicy = ready;
    }
}

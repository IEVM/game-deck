using GameDeck.Core.Accounts;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;

namespace GameDeck.Ui.Accounts;

internal static class AccountEndpoints
{
    /// <summary>
    /// Signing out is a form post rather than a link, so another site cannot sign
    /// someone out.
    /// </summary>
    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(AccountPaths.SignOut, async (HttpContext context, IAntiforgery antiforgery, SignInManager<User> signInManager) =>
            {
                // The antiforgery middleware only records a missing or wrong token; an
                // endpoint that reads no form fields has to check the result itself.
                if (!await antiforgery.IsRequestValidAsync(context))
                {
                    return Results.BadRequest();
                }

                await signInManager.SignOutAsync();
                return Results.LocalRedirect(AccountPaths.SignIn);
            })
            .RequireAuthorization(AccountPolicies.SignedIn)
            .DisableAntiforgery();

        return endpoints;
    }
}

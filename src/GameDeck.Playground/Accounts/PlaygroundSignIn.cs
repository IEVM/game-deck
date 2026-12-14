using GameDeck.Core.Accounts;
using GameDeck.Ui.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace GameDeck.Playground.Accounts;

/// <summary>
/// Signs visitors in as the sample owner, so the playground needs no login after a
/// restart, and lets them switch between the sample accounts. It uses the real sign-in
/// cookie and skips only the password and two-factor steps. This exists in the
/// playground only: the production host has no way to skip signing in.
/// </summary>
internal static class PlaygroundSignIn
{
    public const string ViewAsPath = "/playground/view-as";
    public const string SignedOut = "signed-out";

    // Set when someone chose to be signed out, so they can try the real sign-in page.
    private const string StaySignedOutCookie = "GameDeck.Playground.SignedOut";

    public static WebApplication UseAutomaticSignIn(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (IsPageRequest(context.Request)
                && !context.Request.Cookies.ContainsKey(StaySignedOutCookie)
                && !(await context.AuthenticateAsync(IdentityConstants.ApplicationScheme)).Succeeded)
            {
                await SignInAsync(context, SampleAccounts.OwnerName);

                // The new cookie applies from the next request on.
                context.Response.Redirect(context.Request.PathBase + context.Request.Path + context.Request.QueryString);
                return;
            }

            await next(context);
        });

        return app;
    }

    public static IEndpointRouteBuilder MapViewAs(this IEndpointRouteBuilder endpoints)
    {
        // A form post with an antiforgery token, like every other change.
        endpoints.MapPost(ViewAsPath, async (HttpContext context, [FromForm] string account) =>
        {
            if (account == SignedOut)
            {
                await context.RequestServices.GetRequiredService<SignInManager<User>>().SignOutAsync();
                context.Response.Cookies.Append(StaySignedOutCookie, "1", new CookieOptions { HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax });
                return Results.LocalRedirect(AccountPaths.SignIn);
            }

            if (!await SignInAsync(context, account))
            {
                return Results.BadRequest();
            }

            context.Response.Cookies.Delete(StaySignedOutCookie);
            return Results.LocalRedirect("/");
        }).AllowAnonymous();

        return endpoints;
    }

    private static async Task<bool> SignInAsync(HttpContext context, string account)
    {
        var signIn = context.RequestServices.GetRequiredService<SignInManager<User>>();
        var user = await SampleAccounts.FindAsync(signIn.UserManager, account);
        if (user is null)
        {
            return false;
        }

        await signIn.SignInAsync(user, isPersistent: false);
        return true;
    }

    // A page opened in the browser, not a script, stylesheet or Blazor's connection, and
    // not the account pages, which must stay reachable to try them out.
    private static bool IsPageRequest(HttpRequest request) =>
        HttpMethods.IsGet(request.Method)
        && request.Headers.Accept.ToString().Contains("text/html", StringComparison.Ordinal)
        && !request.Path.StartsWithSegments("/account", StringComparison.OrdinalIgnoreCase);
}

using GameDeck.Core.Accounts;
using GameDeck.Ui.Accounts;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace GameDeck.Ui;

public static class UiServiceCollectionExtensions
{
    /// <summary>
    /// Adds the services of GameDeck.Ui: Blazor components with interactive server
    /// rendering, MudBlazor, and signing in with the accounts from GameDeck.Core.
    /// </summary>
    public static IServiceCollection AddUi(this IServiceCollection services, Action<UiOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddRazorComponents()
            .AddInteractiveServerComponents();
        services.AddMudServices();
        AddSignIn(services);

        // Tell browsers to use HTTPS for a year once they have seen the panel over it.
        services.AddHsts(hsts => hsts.MaxAge = TimeSpan.FromDays(365));

        // Responses do not name the web server.
        services.Configure<KestrelServerOptions>(kestrel => kestrel.AddServerHeader = false);

        var options = services.AddOptions<UiOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        return services;
    }

    private static void AddSignIn(IServiceCollection services)
    {
        services.AddCascadingAuthenticationState();
        services.AddScoped<AuthenticationStateProvider, RevalidatingAuthenticationStateProvider>();

        services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddIdentityCookies();

        // Cookies are only sent over HTTPS (tailscale serve provides it; browsers treat
        // localhost as secure), and the __Host- prefix keeps them from being set by another subdomain.
        services.ConfigureApplicationCookie(cookie =>
        {
            cookie.Cookie.Name = "__Host-GameDeck";
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            cookie.Cookie.SameSite = SameSiteMode.Lax;
            cookie.ExpireTimeSpan = TimeSpan.FromDays(14);
            cookie.SlidingExpiration = true;
            cookie.LoginPath = AccountPaths.SignIn;
            cookie.LogoutPath = AccountPaths.SignOut;
            cookie.AccessDeniedPath = AccountPaths.AccessDenied;
        });
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, cookie =>
        {
            cookie.Cookie.Name = "__Host-GameDeck.TwoFactor";
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        });
        // Antiforgery refuses to work over plain HTTP when its cookie is HTTPS-only, and
        // the hosts run on http://localhost while developing. Behind tailscale serve requests
        // are HTTPS, so the cookie is secure there. It only pairs with the token in each form.
        services.AddAntiforgery(antiforgery =>
        {
            antiforgery.Cookie.Name = "GameDeck.Antiforgery";
            antiforgery.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        });

        // Requests check the cookie against the database every minute, so a reset
        // password or a disabled account ends sessions within a minute.
        services.Configure<SecurityStampValidatorOptions>(validator => validator.ValidationInterval = TimeSpan.FromMinutes(1));

        new IdentityBuilder(typeof(User), services)
            .AddSignInManager()
            .AddClaimsPrincipalFactory<GameDeckClaimsPrincipalFactory>();

        services.AddAuthorization(AccountPolicies.Add);
        services.AddScoped<SignInActivity>();
        services.AddHostedService<SetupCodeAnnouncer>();
    }
}

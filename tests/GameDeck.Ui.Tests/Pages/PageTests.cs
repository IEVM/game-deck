using System.Security.Claims;
using Bunit;
using GameDeck.Core;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>
/// Renders pages with bUnit on the panel's own services, wired as the hosts wire them,
/// signed in as the owner.
/// </summary>
public abstract class PageTests : BunitContext, IAsyncLifetime
{
    protected TestServices Panel { get; private set; } = null!;

    protected Actor Owner { get; private set; } = null!;

    protected static CancellationToken Cancellation => Xunit.TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        Panel = await TestServices.StartAsync();
        Owner = await Panel.CreateOwnerAsync();

        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;

        // Singletons, such as the container monitor, come straight from the panel. A page's
        // own scope (OwningComponentBase) is opened in bUnit's services, so it opens one in
        // the panel's to get its scoped services from.
        Services.AddFallbackServiceProvider(Panel.Provider);
        Services.AddScoped(_ => new PanelScope(Panel.CreateScope()));
        UsesScoped<ServerManagement>();

        var authorization = AddAuthorization();
        authorization.SetAuthorized(TestAccounts.OwnerName);
        authorization.SetClaims(new Claim(ClaimTypes.NameIdentifier, Owner.UserId!.Value.Value.ToString()));
    }

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Panel.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private void UsesScoped<TService>()
        where TService : class =>
        Services.AddScoped(services => services.GetRequiredService<PanelScope>().Scope.ServiceProvider.GetRequiredService<TService>());

    private sealed class PanelScope(AsyncServiceScope scope) : IAsyncDisposable
    {
        public AsyncServiceScope Scope => scope;

        public ValueTask DisposeAsync() => scope.DisposeAsync();
    }
}

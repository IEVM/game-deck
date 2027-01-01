using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using GameDeck.Core;
using GameDeck.Core.Accounts;
using GameDeck.Core.Backups;
using GameDeck.Core.Capacity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Combinations;
using GameDeck.Core.GameData;
using GameDeck.Core.Schedules;
using GameDeck.Core.Servers;
using GameDeck.Core.Updates;
using GameDeck.Testing;
using GameDeck.Ui.Accounts;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>
/// Renders pages with bUnit on the panel's own services, wired as the hosts wire them,
/// with a secret key unless a test says otherwise, signed in as the owner unless a test
/// signs in as someone else.
/// </summary>
public abstract class PageTests : BunitContext, IAsyncLifetime
{
    private BunitAuthorizationContext _authorization = null!;
    private TestSecretKey? _secretKey;

    protected TestServices Panel { get; private set; } = null!;

    protected Actor Owner { get; private set; } = null!;

    protected static CancellationToken Cancellation => Xunit.TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        // bUnit waits a second by default, too short when every test project runs at once.
        DefaultWaitTimeout = Eventually.Patience;

        _secretKey = HasSecretKey ? new TestSecretKey() : null;
        Panel = await TestServices.StartAsync(services =>
        {
            _secretKey?.AddTo(services);
            ConfigurePanel(services);
        });
        Owner = await Panel.CreateOwnerAsync();

        Services.AddMudServices();

        // The token a page renders for its forms and the upload; the host checks it, not bUnit.
        Services.AddSingleton<AntiforgeryStateProvider, PageToken>();
        JSInterop.Mode = JSRuntimeMode.Loose;

        // Singletons, such as the container monitor, come straight from the panel. A page's
        // own scope (OwningComponentBase) is opened in bUnit's services, so it opens one in
        // the panel's to get its scoped services from.
        Services.AddFallbackServiceProvider(Panel.Provider);

        // bUnit has a clock of its own; pages tell the time on the panel's.
        Services.AddSingleton<TimeProvider>(Panel.Time);
        Services.AddScoped(_ => new PanelScope(Panel.CreateScope()));
        UsesScoped<ServerManagement>();
        UsesScoped<ServerControl>();
        UsesScoped<ServerLogs>();
        UsesScoped<ServerAccess>();
        UsesScoped<ServerCapacity>();
        UsesScoped<ServerCombinations>();
        UsesScoped<ServerGames>();
        UsesScoped<GameUpdates>();
        UsesScoped<WorldRestores>();
        UsesScoped<AccountManagement>();
        UsesScoped<PanelUpdates>();
        UsesScoped<CatalogVersions>();
        UsesScoped<BackupDestinations>();
        UsesScoped<BackupRetentionPolicy>();
        UsesScoped<OldBackupFlagSetting>();
        UsesScoped<OldBackups>();
        UsesScoped<BackupChecks>();
        UsesScoped<ServerBackups>();
        UsesScoped<WorldBackups>();
        UsesScoped<ServerSchedules>();
        UsesScoped<ServerPlayers>();

        _authorization = AddAuthorization();
        await SignInAsync(Owner);
    }

    /// <summary>Whether the panel has a secret key, as install.sh gives it.</summary>
    protected virtual bool HasSecretKey => true;

    /// <summary>Changes the panel's services before it starts, such as the release it runs.</summary>
    protected virtual void ConfigurePanel(IServiceCollection services)
    {
    }

    /// <summary>
    /// Signs in as this account, with the claims the sign-in cookie would carry and the
    /// policies they meet, as if its setup were done, for the pages rendered next.
    /// </summary>
    protected async Task SignInAsync(Actor actor)
    {
        var user = await Panel.FindUserAsync(actor);
        _authorization.SetAuthorized(user.UserName ?? throw new InvalidOperationException("Every account has a user name."));
        _authorization.SetClaims(
            new Claim(ClaimTypes.NameIdentifier, user.UserId.Value.ToString()),
            new Claim(AccountClaims.Role, user.Role.ToString()));
        _authorization.SetPolicies(user.IsOwner
            ? [AccountPolicies.SignedIn, AccountPolicies.Ready, AccountPolicies.Owner]
            : [AccountPolicies.SignedIn, AccountPolicies.Ready]);
    }

    /// <summary>Signs out, for the pages rendered next.</summary>
    protected void SignOut() => _authorization.SetNotAuthorized();

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await Panel.DisposeAsync();
        _secretKey?.Dispose();
        GC.SuppressFinalize(this);
    }

    private void UsesScoped<TService>()
        where TService : class =>
        Services.AddScoped(services => services.GetRequiredService<PanelScope>().Scope.ServiceProvider.GetRequiredService<TService>());

    private sealed class PageToken : AntiforgeryStateProvider
    {
        public override AntiforgeryRequestToken GetAntiforgeryToken() => new("page-token", "__RequestVerificationToken");
    }

    private sealed class PanelScope(AsyncServiceScope scope) : IAsyncDisposable
    {
        public AsyncServiceScope Scope => scope;

        public ValueTask DisposeAsync() => scope.DisposeAsync();
    }
}

using System.Net;
using GameDeck.Core;
using GameDeck.Core.Accounts;
using GameDeck.Core.Containers;
using GameDeck.Core.Updates;
using GameDeck.Persistence.Secrets;
using GameDeck.Simulation;
using GameDeck.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;

namespace GameDeck.Web.Tests;

/// <summary>
/// The production host on a fresh database in its own temporary folder, with a secret key
/// of its own unless made without, a clock the test controls, and its log kept for
/// assertions. Its containers, updater and releases are simulated, so the tests need neither Docker nor GitHub; the adapters have their own tests.
/// </summary>
public sealed class PanelFactory : WebApplicationFactory<Program>
{
    public const string OwnerName = "lukas";
    public const string OwnerPassword = "correct horse battery staple";

    private static readonly Uri _https = new("https://localhost");

    private readonly DirectoryInfo _dataDirectory;

    // Set when a restarted panel takes over the folder, which it then deletes.
    private bool _handedOver;

    public PanelFactory()
        : this(Directory.CreateTempSubdirectory("gamedeck-web-tests-"), DateTimeOffset.UtcNow, SecretKey.Generate())
    {
    }

    private PanelFactory(DirectoryInfo dataDirectory, DateTimeOffset now, string? secretKey)
    {
        _dataDirectory = dataDirectory;
        Clock = new FakeTimeProvider(now);
        SecretKeyValue = secretKey;
    }

    /// <summary>The panel's secret key, as install.sh writes it, or nothing for a panel without one.</summary>
    public string? SecretKeyValue { get; }

    /// <summary>A panel without a secret key, as in development or before install.sh made one.</summary>
    public static PanelFactory WithoutSecretKey() =>
        new(Directory.CreateTempSubdirectory("gamedeck-web-tests-"), DateTimeOffset.UtcNow, secretKey: null);

    public DirectoryInfo DataDirectory => _dataDirectory;

    /// <summary>
    /// The panel's clock, starting at the real time; move it with <c>Advance</c>. Sign-in
    /// cookies, their checks and lockouts all follow it.
    /// </summary>
    public FakeTimeProvider Clock { get; }

    /// <summary>Everything the panel has logged since it started.</summary>
    public FakeLogCollector Logs => Services.GetFakeLogCollector();

    /// <summary>Follows redirects and keeps cookies, like a browser.</summary>
    /// <param name="cookies">The browser's cookies, to keep them across a restart.</param>
    public Browser CreateBrowser(CookieContainer? cookies = null) =>
        new(CreateDefaultClient(_https, new RedirectHandler(), new CookieContainerHandler(cookies ?? new CookieContainer())));

    /// <summary>For asserting a redirect itself rather than where it leads.</summary>
    public HttpClient CreateClientWithoutRedirects() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = _https, AllowAutoRedirect = false });

    /// <summary>
    /// Stops this panel and starts it again on the same data, as an update or a reboot
    /// would. The new panel owns the data folder from then on.
    /// </summary>
    public Task<PanelFactory> RestartAsync() => RestartAsync(SecretKeyValue);

    /// <summary>Restarts the panel, as <see cref="RestartAsync()"/> does, with another secret key, or none.</summary>
    public async Task<PanelFactory> RestartAsync(string? secretKey)
    {
        var now = Clock.GetUtcNow();
        await base.DisposeAsync();
        _handedOver = true;
        return new PanelFactory(_dataDirectory, now, secretKey);
    }

    /// <summary>Sets up the panel as its owner would, two-factor included; returns the authenticator key.</summary>
    public async Task<string> CreateOwnerAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        var setupCode = scope.ServiceProvider.GetRequiredService<SetupCode>().Value;
        Succeed(await scope.ServiceProvider.GetRequiredService<OwnerSetup>().CreateOwnerAsync(setupCode, OwnerName, OwnerPassword));

        var owner = await OwnerActorAsync(scope.ServiceProvider);
        var security = scope.ServiceProvider.GetRequiredService<AccountSecurity>();
        var key = (await security.GetAuthenticatorSetupAsync(owner)).Value.SharedKey;
        Succeed(await security.EnableTwoFactorAsync(owner, Totp.Compute(key, DateTimeOffset.UtcNow)));
        return key;
    }

    /// <summary>Adds a friend as the owner; returns their temporary password.</summary>
    public async Task<string> CreateFriendAsync(string userName)
    {
        await using var scope = Services.CreateAsyncScope();
        var owner = await OwnerActorAsync(scope.ServiceProvider);
        var created = await scope.ServiceProvider.GetRequiredService<AccountManagement>().CreateFriendAsync(owner, userName);
        Succeed(created);
        return created.Value.Password;
    }

    /// <summary>A browser signed in as the owner, through the sign-in pages, two-factor included.</summary>
    /// <param name="authenticatorKey">The key <see cref="CreateOwnerAsync"/> returned.</param>
    /// <param name="cancellationToken">Ends it.</param>
    public async Task<Browser> SignInAsOwnerAsync(string authenticatorKey, CancellationToken cancellationToken)
    {
        var browser = CreateBrowser();
        var signIn = await browser.OpenAsync("/account/sign-in", cancellationToken);
        var code = await browser.SubmitAsync(signIn, "sign-in", new Dictionary<string, string>
        {
            ["Input.UserName"] = OwnerName,
            ["Input.Password"] = OwnerPassword,
        }, cancellationToken);
        var signedIn = await browser.SubmitAsync(code, "sign-in-two-factor", new Dictionary<string, string>
        {
            ["Input.Code"] = Totp.Compute(authenticatorKey, DateTimeOffset.UtcNow),
        }, cancellationToken);
        signedIn.Path.ShouldBe("/");
        return browser;
    }

    /// <summary>A browser signed in as a new friend, who has put a password of their own in place of the temporary one.</summary>
    public async Task<Browser> SignInAsNewFriendAsync(string userName, string password, CancellationToken cancellationToken)
    {
        var temporary = await CreateFriendAsync(userName);
        var browser = CreateBrowser();
        var signIn = await browser.OpenAsync("/account/sign-in", cancellationToken);
        var change = await browser.SubmitAsync(signIn, "sign-in", new Dictionary<string, string>
        {
            ["Input.UserName"] = userName,
            ["Input.Password"] = temporary,
        }, cancellationToken);
        var home = await browser.SubmitAsync(change, "change-password", new Dictionary<string, string>
        {
            ["Input.CurrentPassword"] = temporary,
            ["Input.NewPassword"] = password,
            ["Input.ConfirmPassword"] = password,
        }, cancellationToken);
        home.Path.ShouldBe("/");
        return browser;
    }

    /// <summary>The form token every signed-in page carries, in its sign-out form.</summary>
    public static async Task<string> FormTokenAsync(Browser browser, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(browser);
        var page = await browser.OpenAsync("/", cancellationToken);
        return page.Document.QuerySelector("input[name=__RequestVerificationToken]").ShouldNotBeNull().GetAttribute("value").ShouldNotBeNull();
    }

    /// <summary>Changes an account as the owner would on the Users page.</summary>
    public async Task ManageAsync(string userName, Func<AccountManagement, Actor, UserId, Task<Result>> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        await using var scope = Services.CreateAsyncScope();
        var owner = await OwnerActorAsync(scope.ServiceProvider);
        var account = await FindUserAsync(scope.ServiceProvider, userName);
        Succeed(await change(scope.ServiceProvider.GetRequiredService<AccountManagement>(), owner, account.UserId));
    }

    /// <summary>Loads an account fresh from the database.</summary>
    public async Task<User> FindUserAsync(string userName)
    {
        await using var scope = Services.CreateAsyncScope();
        return await FindUserAsync(scope.ServiceProvider, userName);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("DataDirectory", _dataDirectory.FullName);
        if (SecretKeyValue is not null)
        {
            // In the data folder only to go away with it; install.sh keeps it outside.
            var keyFile = Path.Combine(_dataDirectory.FullName, "secret-key");
            File.WriteAllText(keyFile, SecretKeyValue + "\n");
            builder.UseSetting("Secrets:KeyFile", keyFile);
        }

        builder.ConfigureLogging(logging => logging.AddFakeLogging());
        builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(Clock));
            services.RemoveAll<IContainerRuntime>();
            services.RemoveAll<IUpdater>();
            services.RemoveAll<IReleaseFeed>();
            services.AddSimulation();
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (!_handedOver)
        {
            _dataDirectory.Delete(recursive: true);
        }
    }

    private static async Task<User> FindUserAsync(IServiceProvider services, string userName) =>
        await services.GetRequiredService<UserManager<User>>().FindByNameAsync(userName)
        ?? throw new InvalidOperationException($"No account named {userName}.");

    private static async Task<Actor> OwnerActorAsync(IServiceProvider services) =>
        Actor.ForUser((await FindUserAsync(services, OwnerName)).UserId);

    private static void Succeed(Result result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Test setup failed: {result.Error}");
        }
    }
}

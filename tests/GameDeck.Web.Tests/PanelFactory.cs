using GameDeck.Core;
using GameDeck.Core.Accounts;
using GameDeck.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Web.Tests;

/// <summary>The production host on a fresh database in its own temporary folder.</summary>
public sealed class PanelFactory : WebApplicationFactory<Program>
{
    public const string OwnerName = "lukas";
    public const string OwnerPassword = "correct horse battery staple";

    private static readonly Uri _https = new("https://localhost");

    private readonly DirectoryInfo _dataDirectory = Directory.CreateTempSubdirectory("gamedeck-web-tests-");

    public DirectoryInfo DataDirectory => _dataDirectory;

    /// <summary>Follows redirects and keeps cookies, like a browser.</summary>
    public Browser CreateBrowser() => new(CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = _https }));

    /// <summary>For asserting a redirect itself rather than where it leads.</summary>
    public HttpClient CreateClientWithoutRedirects() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = _https, AllowAutoRedirect = false });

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

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("DataDirectory", _dataDirectory.FullName);

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _dataDirectory.Delete(recursive: true);
    }

    private static async Task<Actor> OwnerActorAsync(IServiceProvider services)
    {
        var owner = await services.GetRequiredService<UserManager<User>>().FindByNameAsync(OwnerName);
        return Actor.ForUser(owner!.UserId);
    }

    private static void Succeed(Result result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Test setup failed: {result.Error}");
        }
    }
}

using GameDeck.Core;
using GameDeck.Core.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Testing;

/// <summary>Creates accounts through the real use cases, for tests that need someone to act.</summary>
public static class TestAccounts
{
    public const string OwnerName = "owner";
    public const string OwnerPassword = "correct horse battery staple";

    public static async Task<Actor> CreateOwnerAsync(this TestServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateScope();
        var setup = scope.ServiceProvider.GetRequiredService<OwnerSetup>();
        var code = scope.ServiceProvider.GetRequiredService<SetupCode>().Value;

        var created = await setup.CreateOwnerAsync(code, OwnerName, OwnerPassword);
        created.Succeeded.ShouldBeTrueWith(created.Error);

        return await FindActorAsync(scope, OwnerName);
    }

    public static async Task<(Actor Friend, TemporaryPassword Password)> CreateFriendAsync(
        this TestServices services,
        Actor owner,
        string userName)
    {
        ArgumentNullException.ThrowIfNull(services);

        await using var scope = services.CreateScope();
        var created = await scope.ServiceProvider.GetRequiredService<AccountManagement>().CreateFriendAsync(owner, userName);
        created.Succeeded.ShouldBeTrueWith(created.Error);

        return (await FindActorAsync(scope, userName), created.Value);
    }

    /// <summary>Loads an account fresh from the database, in its own scope.</summary>
    public static async Task<User> FindUserAsync(this TestServices services, Actor actor)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(actor);

        await using var scope = services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<User>>().FindByIdAsync(actor.UserId.ToString()!);
        return user ?? throw new InvalidOperationException($"No user {actor.UserId}.");
    }

    private static async Task<Actor> FindActorAsync(AsyncServiceScope scope, string userName)
    {
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<User>>().FindByNameAsync(userName);
        return Actor.ForUser(user!.UserId);
    }

    private static void ShouldBeTrueWith(this bool succeeded, Error? error)
    {
        if (!succeeded)
        {
            throw new InvalidOperationException($"Test setup failed: {error}");
        }
    }
}

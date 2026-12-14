using GameDeck.Core.Accounts;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Playground.Accounts;

/// <summary>
/// The accounts the playground starts with: an owner with two-factor authentication,
/// and a friend, as the panel would have after a while.
/// </summary>
internal static class SampleAccounts
{
    public const string OwnerName = "owner";
    public const string OwnerPassword = "playground-owner";

    /// <summary>Fixed, so the owner's sign-in can be tried with an authenticator app.</summary>
    public const string OwnerAuthenticatorKey = "GAMEDECKPLAYGROUNDOWNERKEYABCDEF";

    public const string FriendName = "friend";
    public const string FriendPassword = "playground-friend";

    public const string Hint =
        $"Playground accounts: {FriendName} / {FriendPassword}, and {OwnerName} / {OwnerPassword} " +
        $"with the authenticator key {OwnerAuthenticatorKey}.";

    public static async Task CreateAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();

        var owner = new User(OwnerName, AccountRole.Owner, now) { TwoFactorEnabled = true };
        await CreateAsync(users, owner, OwnerPassword);
        var keys = (IUserAuthenticatorKeyStore<User>)scope.ServiceProvider.GetRequiredService<IUserStore<User>>();
        await keys.SetAuthenticatorKeyAsync(owner, OwnerAuthenticatorKey, CancellationToken.None);
        await users.UpdateAsync(owner);

        await CreateAsync(users, new User(FriendName, AccountRole.Friend, now), FriendPassword);
    }

    /// <summary>The account to act as, by the name the "View as" switch uses.</summary>
    public static Task<User?> FindAsync(UserManager<User> users, string account) => account switch
    {
        OwnerName or FriendName => users.FindByNameAsync(account),
        _ => Task.FromResult<User?>(null),
    };

    private static async Task CreateAsync(UserManager<User> users, User user, string password)
    {
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            throw new InvalidOperationException(
                $"Could not create the sample account {user.UserName}: {string.Join(" ", created.Errors.Select(error => error.Description))}");
        }
    }
}

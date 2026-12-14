using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Accounts;

internal static class UserManagerExtensions
{
    /// <summary>
    /// The actor's account, if it exists and is enabled. Use cases look the actor up rather
    /// than trusting what the sign-in cookie said, so a disabled account or a changed role
    /// counts at once.
    /// </summary>
    public static async Task<User?> FindActiveAsync(this UserManager<User> users, Actor actor)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(actor);

        if (actor.UserId is not { } id)
        {
            return null;
        }

        var user = await users.FindByIdAsync(id.ToString());
        return user is { IsDisabled: false } ? user : null;
    }
}

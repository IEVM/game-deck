using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Accounts;

/// <summary>
/// Tells Identity's sign-in that a disabled account may not sign in. Identity asks this
/// because <c>SignIn.RequireConfirmedAccount</c> is on.
/// </summary>
internal sealed class EnabledAccountConfirmation : IUserConfirmation<User>
{
    public Task<bool> IsConfirmedAsync(UserManager<User> manager, User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return Task.FromResult(!user.IsDisabled);
    }
}

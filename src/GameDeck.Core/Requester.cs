using GameDeck.Core.Accounts;

namespace GameDeck.Core;

/// <summary>Who asked for something the panel does, as the activity log names them.</summary>
/// <param name="UserId">The user, or null for a part of the panel acting on its own.</param>
/// <param name="Name">The user's name, or that part's, such as "Schedule".</param>
public readonly record struct Requester(UserId? UserId, string Name)
{
    public static Requester Of(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new(user.UserId, user.UserName ?? string.Empty);
    }

    /// <summary>A part of the panel acting on its own.</summary>
    public static Requester System(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new(null, name);
    }
}

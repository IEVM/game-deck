using GameDeck.Core.Accounts;

namespace GameDeck.Core;

/// <summary>
/// Who asks for an operation. Every use case takes one explicitly, so permission checks
/// and the activity log never depend on ambient state such as the current request.
/// </summary>
public sealed record Actor
{
    private Actor(UserId? userId, string? systemName)
    {
        UserId = userId;
        SystemName = systemName;
    }

    /// <summary>Someone who is not signed in, such as a person trying to sign in.</summary>
    public static Actor Anonymous { get; } = new(null, null);

    /// <summary>The signed-in user, when the actor is one.</summary>
    public UserId? UserId { get; }

    /// <summary>The part of the panel acting on its own, such as "Scheduler".</summary>
    public string? SystemName { get; }

    public static Actor ForUser(UserId userId) => new(userId, null);

    public static Actor ForSystem(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new Actor(null, name);
    }
}

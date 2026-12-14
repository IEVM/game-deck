namespace GameDeck.Core.Accounts;

/// <summary>Identifies a user, so a user's ID cannot be mixed up with another ID by accident.</summary>
public readonly record struct UserId(Guid Value)
{
    public override string ToString() => Value.ToString();
}

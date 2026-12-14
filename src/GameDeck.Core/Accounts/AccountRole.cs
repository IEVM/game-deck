namespace GameDeck.Core.Accounts;

public enum AccountRole
{
    /// <summary>Runs the panel: has every permission and manages the other accounts. There is one.</summary>
    Owner,

    /// <summary>Someone the owner invited, such as a sibling; does what the owner allows.</summary>
    Friend,
}

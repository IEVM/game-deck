namespace GameDeck.Core.Accounts;

/// <summary>The expected refusals of account operations.</summary>
public static class AccountErrors
{
    public static Error NotAllowed { get; } = new(
        "accounts.not-allowed",
        "Only the owner can do this.");

    public static Error NotFound { get; } = new(
        "accounts.not-found",
        "This account no longer exists. Reload the page.");

    public static Error OwnerAlreadyExists { get; } = new(
        "accounts.owner-exists",
        "The panel is already set up. Sign in instead.");

    public static Error WrongSetupCode { get; } = new(
        "accounts.wrong-setup-code",
        "That setup code is not right. Copy it again from the panel's log.");

    public static Error NoOwner { get; } = new(
        "accounts.no-owner",
        "The panel has no owner yet. Open it and enter the setup code from its log.");

    public static Error NotForOwner { get; } = new(
        "accounts.not-for-owner",
        "The owner account cannot be changed this way.");

    public static Error OwnerNeedsTwoFactor { get; } = new(
        "accounts.owner-needs-two-factor",
        "The owner account always needs two-factor authentication.");

    public static Error WrongCode { get; } = new(
        "accounts.wrong-code",
        "That code is not right. Check the time on your phone and try the newest code.");

    /// <summary>Identity refused the change, for example because a password is too short.</summary>
    public static Error Rejected(string message) => new("accounts.rejected", message);
}

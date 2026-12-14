namespace GameDeck.Core.Accounts;

/// <summary>An account as the owner's user list shows it.</summary>
public sealed record AccountSummary(
    UserId Id,
    string UserName,
    AccountRole Role,
    DateTimeOffset CreatedAt,
    bool TwoFactorEnabled,
    bool MustChangePassword,
    bool IsDisabled,
    DateTimeOffset? LockedOutUntil);

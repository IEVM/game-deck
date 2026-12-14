using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Accounts;

/// <summary>
/// A panel account. Identity's base class holds the sign-in data (password hash,
/// lockout, authenticator key); this class adds what GameDeck needs.
/// </summary>
public sealed class User : IdentityUser<Guid>
{
    public User(string userName, AccountRole role, DateTimeOffset createdAt)
        : base(userName)
    {
        Id = Guid.CreateVersion7(createdAt);
        Role = role;
        CreatedAt = createdAt;
    }

    // For EF Core, which sets the properties itself.
    private User()
    {
    }

    public UserId UserId => new(Id);

    public AccountRole Role { get; private set; }

    public bool IsOwner => Role == AccountRole.Owner;

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// Set when the owner chose the password: the user has to pick their own before
    /// doing anything else.
    /// </summary>
    public bool MustChangePassword { get; set; }

    /// <summary>When the owner disabled the account; null while it may sign in.</summary>
    public DateTimeOffset? DisabledAt { get; private set; }

    public bool IsDisabled => DisabledAt is not null;

    public void Disable(DateTimeOffset at) => DisabledAt ??= at;

    public void Enable() => DisabledAt = null;
}

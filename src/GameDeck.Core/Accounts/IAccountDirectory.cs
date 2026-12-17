namespace GameDeck.Core.Accounts;

/// <summary>Reads accounts for display. Changes go through Identity's UserManager instead.</summary>
public interface IAccountDirectory
{
    Task<bool> OwnerExistsAsync(CancellationToken cancellationToken = default);

    /// <summary>The owner's account; null before the panel is set up.</summary>
    Task<UserId?> FindOwnerAsync(CancellationToken cancellationToken = default);

    /// <summary>All accounts, the owner first, then by name.</summary>
    Task<IReadOnlyList<AccountSummary>> ListAsync(CancellationToken cancellationToken = default);
}

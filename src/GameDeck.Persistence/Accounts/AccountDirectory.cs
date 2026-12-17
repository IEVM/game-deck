using GameDeck.Core.Accounts;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Accounts;

internal sealed class AccountDirectory(IDbContextFactory<GameDeckDbContext> contexts) : IAccountDirectory
{
    public async Task<bool> OwnerExistsAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.Users.AnyAsync(user => user.Role == AccountRole.Owner, cancellationToken);
    }

    public async Task<UserId?> FindOwnerAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var id = await context.Users
            .Where(user => user.Role == AccountRole.Owner)
            .Select(user => (Guid?)user.Id)
            .SingleOrDefaultAsync(cancellationToken);
        return id is { } owner ? new UserId(owner) : null;
    }

    public async Task<IReadOnlyList<AccountSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.Users
            .OrderBy(user => user.Role == AccountRole.Owner ? 0 : 1)
            .ThenBy(user => user.NormalizedUserName)
            .Select(user => new AccountSummary(
                new UserId(user.Id),
                user.UserName!,
                user.Role,
                user.CreatedAt,
                user.TwoFactorEnabled,
                user.MustChangePassword,
                user.DisabledAt != null,
                user.LockoutEnd))
            .ToListAsync(cancellationToken);
    }
}

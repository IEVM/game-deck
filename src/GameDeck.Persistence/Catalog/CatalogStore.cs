using GameDeck.Core.Catalog;
using GameDeck.Core.Updates;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Catalog;

/// <summary>The kept catalog versions, and the manifests of the one in use, which are the panel's catalog.</summary>
internal sealed class CatalogStore(IDbContextFactory<GameDeckDbContext> contexts) : ICatalogStore, ICatalogSource
{
    public async Task<CatalogVersion?> FindAsync(CatalogVersionState state, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var stored = await context.CatalogVersions.AsNoTracking()
            .Include(version => version.Manifests)
            .SingleOrDefaultAsync(version => version.State == state, cancellationToken);
        return stored?.ToVersion();
    }

    public async Task KeepWaitingAsync(CatalogVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.CatalogVersions.Where(kept => kept.State == CatalogVersionState.Waiting).ExecuteDeleteAsync(cancellationToken);
        context.CatalogVersions.Add(StoredCatalogVersion.From(version, CatalogVersionState.Waiting));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> UseWaitingAsync(ReleaseVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var number = version.ToString();
        if (!await context.CatalogVersions.AnyAsync(kept => kept.Version == number && kept.State == CatalogVersionState.Waiting, cancellationToken))
        {
            return false;
        }

        // The one in use goes first, as only one may be in use.
        await context.CatalogVersions.Where(kept => kept.State == CatalogVersionState.InUse).ExecuteDeleteAsync(cancellationToken);
        await context.CatalogVersions.Where(kept => kept.Version == number)
            .ExecuteUpdateAsync(kept => kept.SetProperty(each => each.State, CatalogVersionState.InUse), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<CatalogFile>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.CatalogManifests.AsNoTracking()
            .Where(manifest => context.CatalogVersions.Any(version => version.Version == manifest.Version && version.State == CatalogVersionState.InUse))
            .Select(manifest => new CatalogFile(manifest.File, manifest.Text))
            .ToListAsync(cancellationToken);
    }
}

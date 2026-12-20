using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Servers;
using GameDeck.Core.Updates;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Catalog;

/// <summary>
/// The owner's say over the catalog: which version is in use, which one waits and what it
/// changes, asking for a newer one, and putting the one that waits in use. A new version
/// changes which games the panel knows and how it handles them, so only the owner agrees to
/// one, after seeing it.
/// </summary>
public sealed class CatalogVersions(
    UserManager<User> users,
    CatalogDownloads downloads,
    ICatalogStore store,
    GameCatalog catalog,
    IServerStore servers,
    IActivityLog activity,
    TimeProvider time)
{
    /// <summary>
    /// The version in use and its games, the one waiting and what it changes, and the newest
    /// one refused, if any. For the owner only.
    /// </summary>
    public async Task<Result<CatalogVersionsState>> GetAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true })
        {
            return CatalogErrors.OwnerOnly;
        }

        var inUse = await store.FindAsync(CatalogVersionState.InUse, cancellationToken);
        var waiting = await store.FindAsync(CatalogVersionState.Waiting, cancellationToken);
        var changes = waiting is null
            ? []
            : CatalogChanges.Between(inUse?.Files ?? [], waiting.Files, await servers.ListAsync(cancellationToken));
        return new CatalogVersionsState(
            inUse,
            (await catalog.ReadAsync(cancellationToken)).Games,
            waiting,
            changes,
            downloads.Refused);
    }

    /// <summary>Asks for the newest version now, and keeps it waiting if it is newer and can be used. For the owner only.</summary>
    public async Task<Result> CheckAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true })
        {
            return CatalogErrors.OwnerOnly;
        }

        return await downloads.RefreshAsync(cancellationToken);
    }

    /// <summary>Puts the version that waits in use, if it is that one; the one in use before goes. For the owner only.</summary>
    public async Task<Result> UseAsync(Actor actor, ReleaseVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return CatalogErrors.OwnerOnly;
        }

        var before = await store.FindAsync(CatalogVersionState.InUse, cancellationToken);
        if (!await downloads.UseWaitingAsync(version, cancellationToken))
        {
            return CatalogErrors.NotWaiting(version.ToString());
        }

        var details = before is null ? null : $"was {before.Release.Version}";
        await activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), ActivityAction.CatalogUsed, owner.UserId, owner.UserName, version.ToString(), details),
            cancellationToken);
        return Result.Success();
    }
}

/// <summary>The catalog versions the panel keeps, and the newest one it refused.</summary>
/// <param name="InUse">The version in use; null before the owner has used one.</param>
/// <param name="Games">The games the panel knows from the version in use, by name.</param>
/// <param name="Waiting">The version that waits for the owner; null if none does.</param>
/// <param name="Changes">The games the version that waits adds, removes or changes; none if none waits.</param>
/// <param name="Refused">The newest version refused, and why; null if none was.</param>
public sealed record CatalogVersionsState(
    CatalogVersion? InUse,
    IReadOnlyList<GameManifest> Games,
    CatalogVersion? Waiting,
    IReadOnlyList<GameChange> Changes,
    CatalogRefusal? Refused);

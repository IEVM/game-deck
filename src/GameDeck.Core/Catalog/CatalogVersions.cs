using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Updates;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Catalog;

/// <summary>
/// The owner's say over the catalog: which version is in use, which one waits, asking for a
/// newer one, and putting the one that waits in use. A new version changes which games the
/// panel knows and how it handles them, so only the owner agrees to one, after seeing it.
/// </summary>
public sealed class CatalogVersions(
    UserManager<User> users,
    CatalogDownloads downloads,
    ICatalogStore store,
    IActivityLog activity,
    TimeProvider time)
{
    /// <summary>The version in use, the one waiting, and the newest one refused, if any. For the owner only.</summary>
    public async Task<Result<CatalogVersionsState>> GetAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true })
        {
            return CatalogErrors.OwnerOnly;
        }

        return new CatalogVersionsState(
            await store.FindAsync(CatalogVersionState.InUse, cancellationToken),
            await store.FindAsync(CatalogVersionState.Waiting, cancellationToken),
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
        if (!await store.UseWaitingAsync(version, cancellationToken))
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
public sealed record CatalogVersionsState(CatalogVersion? InUse, CatalogVersion? Waiting, CatalogRefusal? Refused);

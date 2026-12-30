using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Backups;

/// <summary>
/// Which backups of each server the destinations keep, <see cref="BackupRetention.Default"/>
/// until the owner sets it. For the owner only.
/// </summary>
public sealed class BackupRetentionPolicy(UserManager<User> users, IBackupRetentionStore store, IActivityLog activity, TimeProvider time)
{
    public static Error Invalid { get; } = new(
        "backup-retention.invalid",
        $"Keep from 0 to {BackupRetention.Most} of each, and more than 0 of one, so some backup stays.");

    public async Task<Result<BackupRetention>> LoadAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true })
        {
            return ServerErrors.OwnerOnly;
        }

        return await CurrentAsync(cancellationToken);
    }

    public async Task<Result> SetAsync(Actor actor, BackupRetention retention, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(retention);

        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (!retention.IsValid)
        {
            return Invalid;
        }

        if (await CurrentAsync(cancellationToken) == retention)
        {
            return Result.Success();
        }

        await store.SetAsync(retention, cancellationToken);
        await activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), ActivityAction.BackupRetentionChanged, owner.UserId, owner.UserName, null, retention.ToString()),
            cancellationToken);
        return Result.Success();
    }

    /// <summary>The policy, for whoever asks: it holds nothing secret.</summary>
    internal async Task<BackupRetention> CurrentAsync(CancellationToken cancellationToken) =>
        await store.FindAsync(cancellationToken) ?? BackupRetention.Default;
}

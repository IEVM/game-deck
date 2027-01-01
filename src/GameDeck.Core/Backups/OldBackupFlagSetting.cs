using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Backups;

/// <summary>
/// When a server's card says its newest backup is old, <see cref="OldBackupFlag.Default"/>
/// until the owner sets it. For the owner only.
/// </summary>
public sealed class OldBackupFlagSetting(UserManager<User> users, IOldBackupFlagStore store, IActivityLog activity, TimeProvider time)
{
    public static Error Invalid { get; } = new(
        "old-backup-flag.invalid",
        $"Say a backup is old after 1 to {OldBackupFlag.Most} days, or never.");

    public async Task<Result<OldBackupFlag>> LoadAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true })
        {
            return ServerErrors.OwnerOnly;
        }

        return await CurrentAsync(cancellationToken);
    }

    public async Task<Result> SetAsync(Actor actor, OldBackupFlag flag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(flag);

        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (!flag.IsValid)
        {
            return Invalid;
        }

        if (await CurrentAsync(cancellationToken) == flag)
        {
            return Result.Success();
        }

        await store.SetAsync(flag, cancellationToken);
        await activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), ActivityAction.OldBackupFlagChanged, owner.UserId, owner.UserName, null, flag.ToString()),
            cancellationToken);
        return Result.Success();
    }

    /// <summary>The setting, for whoever asks: it holds nothing secret.</summary>
    internal async Task<OldBackupFlag> CurrentAsync(CancellationToken cancellationToken) =>
        await store.FindAsync(cancellationToken) ?? OldBackupFlag.Default;
}

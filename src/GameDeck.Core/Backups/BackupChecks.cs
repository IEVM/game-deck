using GameDeck.Core.Accounts;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Backups;

/// <summary>
/// The last check of each backup destination, and checking one now, as the weekly
/// maintenance does (<see cref="BackupCheckRun"/>). For the owner only.
/// </summary>
public sealed class BackupChecks(UserManager<User> users, IBackupCheckStore store, BackupTargets targets, BackupCheckRun run)
{
    public static Error AlreadyChecking { get; } = new(
        "backup-checks.already-checking",
        "This destination is being checked already.");

    /// <summary>The last check of each destination that has been checked.</summary>
    public async Task<Result<IReadOnlyList<BackupCheck>>> ListAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true })
        {
            return ServerErrors.OwnerOnly;
        }

        return Result.Success(await store.ListAsync(cancellationToken));
    }

    /// <summary>Whether some destination's last check found a problem, for the menu; for the owner only, else false.</summary>
    public async Task<bool> AnyFailedAsync(Actor actor, CancellationToken cancellationToken = default) =>
        await ListAsync(actor, cancellationToken) is { Succeeded: true } listed && listed.Value.Any(check => !check.Passed);

    /// <summary>
    /// Begins checking the destination, paused or not, and returns; <see cref="BackupCheckRun"/>
    /// tells when it ends.
    /// </summary>
    public async Task<Result> CheckNowAsync(Actor actor, BackupDestinationId id, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        var loaded = await targets.LoadAsync(withPaused: true, cancellationToken);
        if (!loaded.Succeeded)
        {
            return loaded.Error;
        }

        if (loaded.Value.FirstOrDefault(target => target.Id == id) is not { } target)
        {
            return BackupDestinationErrors.NotFound;
        }

        return run.TryBegin(target, new CheckedBy(owner.UserId, owner.UserName!)) ? Result.Success() : AlreadyChecking;
    }
}

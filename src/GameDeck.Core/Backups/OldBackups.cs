using GameDeck.Core.Accounts;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Backups;

/// <summary>
/// Which servers' newest backup is old, as the owner's <see cref="OldBackupFlag"/> says, for
/// everyone signed in: when a server was backed up is no secret, and where to is not told.
/// </summary>
public sealed class OldBackups(UserManager<User> users, OldBackupFlagSetting setting, INewestBackupStore newest, BackupTargets targets, TimeProvider time)
{
    public async Task<Result<OldBackupReport>> LoadAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is null)
        {
            return ServerErrors.NotSignedIn;
        }

        // Paused destinations count: a server they would back up still has no newer backup.
        var destinations = await targets.LoadAsync(withPaused: true, cancellationToken);
        return new OldBackupReport(
            await setting.CurrentAsync(cancellationToken),
            destinations is { Succeeded: true, Value.Count: > 0 },
            await newest.ListAsync(cancellationToken),
            time.GetUtcNow());
    }
}

/// <summary>What <see cref="OldBackups"/> found, as of <paramref name="Now"/>.</summary>
/// <param name="Flag">When a backup is old.</param>
/// <param name="HaveDestinations">Whether there is a backup destination, paused or not.</param>
/// <param name="Newest">Each server's newest backup; a server never backed up is not in it.</param>
/// <param name="Now">When it was found.</param>
public sealed record OldBackupReport(OldBackupFlag Flag, bool HaveDestinations, IReadOnlyDictionary<ServerId, DateTimeOffset> Newest, DateTimeOffset Now)
{
    /// <summary>
    /// How old the server's newest backup is, if its card should say so: with the flag on and
    /// a destination to back up to, for a server whose world the panel finds, whose newest
    /// backup is older than the flag's days, or that was never backed up. Null otherwise.
    /// </summary>
    public OldBackup? Of(ServerId server, WorldCheck? world)
    {
        if (Flag.Days is not { } days || !HaveDestinations || world is not { State: WorldState.Found })
        {
            return null;
        }

        if (!Newest.TryGetValue(server, out var at))
        {
            return new OldBackup(null);
        }

        return Now - at > TimeSpan.FromDays(days) ? new OldBackup(at) : null;
    }
}

/// <summary>A server's newest backup, which is old: made <paramref name="At"/>, or never if null.</summary>
public sealed record OldBackup(DateTimeOffset? At);

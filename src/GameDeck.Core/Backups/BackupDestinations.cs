using System.Text.RegularExpressions;
using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Backups;

/// <summary>
/// The owner's backup destinations: folders of the backups folder and B2 buckets, each
/// with a backup repository encrypted with the panel's one backup password, which the
/// first destination brings. Adding one opens its repository, or makes one if there is
/// none; removing one never deletes a backup. For the owner only, and only with the
/// panel's secret key, which keeps the secrets in the database encrypted.
/// </summary>
public sealed partial class BackupDestinations(
    UserManager<User> users,
    IBackupSettingsStore settings,
    IBackupStore backups,
    BackupSettingsGate gate,
    IActivityLog activity,
    TimeProvider time)
{
    /// <summary>What the activity log records about backup destinations.</summary>
    public static IReadOnlyList<ActivityAction> Actions { get; } =
    [
        ActivityAction.BackupDestinationAdded,
        ActivityAction.BackupDestinationRenamed,
        ActivityAction.BackupDestinationKeyReplaced,
        ActivityAction.BackupDestinationPaused,
        ActivityAction.BackupDestinationResumed,
        ActivityAction.BackupDestinationRemoved,
        ActivityAction.BackupSettingsForgotten,
    ];

    /// <summary>The destinations, without their secrets.</summary>
    public async Task<Result<BackupDestinationList>> ListAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(actor, cancellationToken);
        if (!loaded.Succeeded)
        {
            return loaded.Error;
        }

        var (_, current) = loaded.Value;
        return new BackupDestinationList(
            current.Password is not null,
            backups.HasBackupsFolder,
            [.. current.Destinations.Select(BackupDestinationSummary.Of)]);
    }

    /// <summary>
    /// Adds a destination, once its repository opens with the backup password, or makes a
    /// new repository there if there is none. The first destination brings the password:
    /// one from <see cref="BackupPassword.Generate"/> that the owner has kept, or the one of
    /// repositories made before. Later ones take none.
    /// </summary>
    public async Task<Result<AddedBackupDestination>> AddAsync(
        Actor actor,
        string name,
        BackupLocation location,
        string? password,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(location);

        using var changing = await gate.EnterAsync(cancellationToken);
        var loaded = await LoadAsync(actor, cancellationToken);
        if (!loaded.Succeeded)
        {
            return loaded.Error;
        }

        var (owner, current) = loaded.Value;
        var checkedName = CheckName(name, current, except: null);
        if (!checkedName.Succeeded)
        {
            return checkedName.Error;
        }

        var checkedLocation = Normalize(location);
        if (!checkedLocation.Succeeded)
        {
            return checkedLocation.Error;
        }

        var where = checkedLocation.Value;
        if (where is FolderBackupLocation && !backups.HasBackupsFolder)
        {
            return BackupDestinationErrors.NoBackupsFolder;
        }

        if (current.Password is not null && password is not null)
        {
            return BackupDestinationErrors.PasswordKept;
        }

        var repositoryPassword = current.Password ?? password;
        if (repositoryPassword is null || !BackupPassword.IsAcceptable(repositoryPassword))
        {
            return BackupDestinationErrors.PasswordNeeded;
        }

        if (current.Destinations.FirstOrDefault(other => SameRepository(other.Location, where)) is { } other)
        {
            return BackupDestinationErrors.AlreadyAdded(other.Name);
        }

        var repository = new BackupRepository(where, repositoryPassword);
        var opened = await backups.OpenAsync(repository, cancellationToken);
        var created = false;
        if (!opened.Succeeded)
        {
            if (opened.Error.Code != BackupErrors.MissingCode)
            {
                return opened.Error;
            }

            var made = await backups.CreateAsync(repository, cancellationToken);
            if (!made.Succeeded)
            {
                return made.Error;
            }

            created = true;
        }

        var added = new BackupDestination(BackupDestinationId.New(), checkedName.Value, where, Paused: false);
        await settings.AddAsync(added, current.Password is null ? repositoryPassword : null, cancellationToken);
        var details = created ? $"{where.Name}, in a new repository" : $"{where.Name}, in the repository there";
        await RecordAsync(ActivityAction.BackupDestinationAdded, owner, added.Name, details, cancellationToken);
        return new AddedBackupDestination(BackupDestinationSummary.Of(added), created);
    }

    public async Task<Result> RenameAsync(Actor actor, BackupDestinationId id, string name, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(name);

        using var changing = await gate.EnterAsync(cancellationToken);
        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (owner, current, destination) = found.Value;
        var checkedName = CheckName(name, current, except: id);
        if (!checkedName.Succeeded)
        {
            return checkedName.Error;
        }

        if (checkedName.Value == destination.Name)
        {
            return Result.Success();
        }

        await settings.UpdateAsync(destination with { Name = checkedName.Value }, cancellationToken);
        await RecordAsync(ActivityAction.BackupDestinationRenamed, owner, checkedName.Value, $"was {destination.Name}", cancellationToken);
        return Result.Success();
    }

    /// <summary>Replaces a B2 destination's application key, once its repository opens with the new one.</summary>
    public async Task<Result> ReplaceB2KeyAsync(
        Actor actor,
        BackupDestinationId id,
        string keyId,
        string key,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keyId);
        ArgumentNullException.ThrowIfNull(key);

        using var changing = await gate.EnterAsync(cancellationToken);
        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (owner, current, destination) = found.Value;
        if (destination.Location is not B2BackupLocation b2)
        {
            return BackupDestinationErrors.NotB2;
        }

        var checkedLocation = Normalize(b2 with { KeyId = keyId, Key = key });
        if (!checkedLocation.Succeeded)
        {
            return checkedLocation.Error;
        }

        // The first destination brought the password, so with a destination there is one.
        var replaced = (B2BackupLocation)checkedLocation.Value;
        var opened = await backups.OpenAsync(new BackupRepository(replaced, current.Password!), cancellationToken);
        if (!opened.Succeeded)
        {
            return opened.Error;
        }

        await settings.UpdateAsync(destination with { Location = replaced }, cancellationToken);
        var details = $"the key {replaced.KeyId} in place of {b2.KeyId}";
        await RecordAsync(ActivityAction.BackupDestinationKeyReplaced, owner, destination.Name, details, cancellationToken);
        return Result.Success();
    }

    /// <summary>Has backups leave the destination out until it is resumed. Its backups stay.</summary>
    public Task<Result> PauseAsync(Actor actor, BackupDestinationId id, CancellationToken cancellationToken = default) =>
        SetPausedAsync(actor, id, paused: true, cancellationToken);

    public Task<Result> ResumeAsync(Actor actor, BackupDestinationId id, CancellationToken cancellationToken = default) =>
        SetPausedAsync(actor, id, paused: false, cancellationToken);

    /// <summary>Takes the destination out of the panel. Its repository and the backups in it stay as they are.</summary>
    public async Task<Result> RemoveAsync(Actor actor, BackupDestinationId id, CancellationToken cancellationToken = default)
    {
        using var changing = await gate.EnterAsync(cancellationToken);
        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (owner, _, destination) = found.Value;
        await settings.RemoveAsync(id, cancellationToken);
        await RecordAsync(ActivityAction.BackupDestinationRemoved, owner, destination.Name, destination.Location.Name, cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// Forgets backup settings that were stored with another secret key, so the owner can
    /// set up the destinations again. The backups in them stay.
    /// </summary>
    public async Task<Result> ForgetLockedAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        using var changing = await gate.EnterAsync(cancellationToken);
        if (await FindOwnerAsync(actor) is not { } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (!settings.KeepsSecrets)
        {
            return BackupDestinationErrors.NoSecretKey;
        }

        var loaded = await settings.LoadAsync(cancellationToken);
        if (loaded.Succeeded)
        {
            return BackupDestinationErrors.NotLocked;
        }

        if (loaded.Error.Code != BackupDestinationErrors.LockedCode)
        {
            return loaded.Error;
        }

        await settings.ForgetAsync(cancellationToken);
        await RecordAsync(ActivityAction.BackupSettingsForgotten, owner, null, "stored with another secret key", cancellationToken);
        return Result.Success();
    }

    private async Task<Result> SetPausedAsync(Actor actor, BackupDestinationId id, bool paused, CancellationToken cancellationToken)
    {
        using var changing = await gate.EnterAsync(cancellationToken);
        var found = await FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (owner, _, destination) = found.Value;
        if (destination.Paused == paused)
        {
            return Result.Success();
        }

        await settings.UpdateAsync(destination with { Paused = paused }, cancellationToken);
        var action = paused ? ActivityAction.BackupDestinationPaused : ActivityAction.BackupDestinationResumed;
        await RecordAsync(action, owner, destination.Name, null, cancellationToken);
        return Result.Success();
    }

    private async Task<Result<(User Owner, BackupSettings Settings)>> LoadAsync(Actor actor, CancellationToken cancellationToken)
    {
        if (await FindOwnerAsync(actor) is not { } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (!settings.KeepsSecrets)
        {
            return BackupDestinationErrors.NoSecretKey;
        }

        var loaded = await settings.LoadAsync(cancellationToken);
        return loaded.Succeeded ? (owner, loaded.Value) : loaded.Error;
    }

    private async Task<Result<(User Owner, BackupSettings Settings, BackupDestination Destination)>> FindAsync(
        Actor actor,
        BackupDestinationId id,
        CancellationToken cancellationToken)
    {
        var loaded = await LoadAsync(actor, cancellationToken);
        if (!loaded.Succeeded)
        {
            return loaded.Error;
        }

        var (owner, current) = loaded.Value;
        return current.Destinations.FirstOrDefault(destination => destination.Id == id) is { } found
            ? (owner, current, found)
            : BackupDestinationErrors.NotFound;
    }

    private static Result<string> CheckName(string name, BackupSettings current, BackupDestinationId? except)
    {
        var trimmed = name.Trim();
        if (trimmed.Length is 0 or > BackupDestination.MaxNameLength || trimmed.Any(char.IsControl))
        {
            return BackupDestinationErrors.InvalidName;
        }

        return current.Destinations.Any(other => other.Id != except && string.Equals(other.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            ? BackupDestinationErrors.NameTaken
            : trimmed;
    }

    // The location as it is kept: without the spaces and outer slashes that copying adds,
    // or refused if it is not one restic can be pointed at.
    private static Result<BackupLocation> Normalize(BackupLocation location)
    {
        switch (location)
        {
            case FolderBackupLocation folder:
                var path = TrimPath(folder.Folder);
                return GameFolder.IsInside(path) ? new FolderBackupLocation(path) : BackupDestinationErrors.InvalidFolder;

            case B2BackupLocation b2:
                var bucket = b2.Bucket.Trim();
                if (!Bucket().IsMatch(bucket))
                {
                    return BackupDestinationErrors.InvalidBucket;
                }

                var inBucket = TrimPath(b2.Path);
                if (!GameFolder.IsInside(inBucket))
                {
                    return BackupDestinationErrors.InvalidFolder;
                }

                var keyId = b2.KeyId.Trim();
                var key = b2.Key.Trim();
                if (!B2Key().IsMatch(keyId) || !B2Key().IsMatch(key))
                {
                    return BackupDestinationErrors.InvalidB2Key;
                }

                return new B2BackupLocation(bucket, inBucket, keyId, key);

            default:
                throw new ArgumentOutOfRangeException(nameof(location), location, "A kind of backup location the panel does not know.");
        }
    }

    private static string TrimPath(string path) => path.Trim().Trim('/');

    private static bool SameRepository(BackupLocation first, BackupLocation second) => (first, second) switch
    {
        (FolderBackupLocation a, FolderBackupLocation b) => a.Folder == b.Folder,
        (B2BackupLocation a, B2BackupLocation b) => string.Equals(a.Bucket, b.Bucket, StringComparison.OrdinalIgnoreCase) && a.Path == b.Path,
        _ => false,
    };

    private async Task<User?> FindOwnerAsync(Actor actor) =>
        await users.FindActiveAsync(actor) is { IsOwner: true } owner ? owner : null;

    private Task RecordAsync(ActivityAction action, User owner, string? name, string? details, CancellationToken cancellationToken) =>
        activity.RecordAsync(new ActivityEntry(time.GetUtcNow(), action, owner.UserId, owner.UserName, name, details), cancellationToken);

    // B2's rule for bucket names.
    [GeneratedRegex("^[A-Za-z0-9-]{6,63}$")]
    private static partial Regex Bucket();

    // Application keys and their IDs are letters, digits and a few signs, never spaces.
    [GeneratedRegex(@"^[\x21-\x7e]{1,256}$")]
    private static partial Regex B2Key();
}

namespace GameDeck.Core.Backups;

/// <summary>The expected refusals of backup destinations.</summary>
public static class BackupDestinationErrors
{
    public const string NoSecretKeyCode = "backup-destinations.no-secret-key";
    public const string LockedCode = "backup-destinations.locked";

    public static Error NoSecretKey { get; } = new(
        NoSecretKeyCode,
        "The panel has no secret key, so it cannot keep the passwords and keys backups need. install.sh makes one; see the deployment guide.");

    public static Error Locked { get; } = new(
        LockedCode,
        "The backup settings were stored with another secret key than the panel's, so the panel cannot read them. Forget them and set up the destinations again, with the backup password you kept; the backups in them stay.");

    public static Error NotLocked { get; } = new(
        "backup-destinations.not-locked",
        "The panel can read its backup settings, so there is nothing to forget. Remove destinations one by one instead.");

    public static Error NotFound { get; } = new(
        "backup-destinations.not-found",
        "This backup destination is no longer in the panel. Reload the page.");

    public static Error InvalidName { get; } = new(
        "backup-destinations.invalid-name",
        $"Give the destination a name of up to {BackupDestination.MaxNameLength} characters.");

    public static Error NameTaken { get; } = new(
        "backup-destinations.name-taken",
        "Another backup destination already has this name.");

    public static Error InvalidFolder { get; } = new(
        "backup-destinations.invalid-folder",
        "Give a folder inside the backups folder, such as gamedeck, with / between folders and none of them . or ..");

    public static Error NoBackupsFolder { get; } = new(
        "backup-destinations.no-backups-folder",
        "This installation has no backups folder, so backups go to B2 only. install.sh gives it one with --backups; see the deployment guide.");

    public static Error InvalidBucket { get; } = new(
        "backup-destinations.invalid-bucket",
        "Give the bucket's name as B2 has it: 6 to 63 letters, digits and dashes.");

    public static Error InvalidB2Key { get; } = new(
        "backup-destinations.invalid-b2-key",
        "Give the application key's ID and the key itself as B2 showed them, without spaces.");

    public static Error NotB2 { get; } = new(
        "backup-destinations.not-b2",
        "This destination is a folder, which has no B2 key.");

    public static Error PasswordNeeded { get; } = new(
        "backup-destinations.password-needed",
        $"The first destination needs the backup password: a new one, or the one of backups made before, of up to {BackupPassword.MaxLength} characters.");

    public static Error PasswordKept { get; } = new(
        "backup-destinations.password-kept",
        "The panel already has its backup password, which every destination uses.");

    public static Error AlreadyAdded(string name) => new(
        "backup-destinations.already-added",
        $"The destination {name} already keeps its backups there.");
}

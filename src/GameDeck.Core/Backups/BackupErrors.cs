namespace GameDeck.Core.Backups;

/// <summary>Why a backup repository could not be used, or a backup not be made.</summary>
public static class BackupErrors
{
    public const string MissingCode = "backups.missing";
    public const string AlreadyThereCode = "backups.already-there";
    public const string WrongPasswordCode = "backups.wrong-password";
    public const string UnreachableCode = "backups.unreachable";
    public const string NoFolderCode = "backups.no-folder";
    public const string FailedCode = "backups.failed";
    public const string NoBackupCode = "backups.no-backup";
    public const string FolderThereCode = "backups.folder-there";
    public const string NotRestoredCode = "backups.not-restored";
    public const string NotForgottenCode = "backups.not-forgotten";
    public const string NotPrunedCode = "backups.not-pruned";
    public const string NotCheckedCode = "backups.not-checked";

    public static Error Missing(BackupLocation location) => new(
        MissingCode,
        $"There is no backup repository in {Name(location)}.");

    public static Error AlreadyThere(BackupLocation location) => new(
        AlreadyThereCode,
        $"There already is a backup repository in {Name(location)}. The panel uses it as it is, with its own password, or not at all.");

    public static Error WrongPassword(BackupLocation location) => new(
        WrongPasswordCode,
        $"The backup repository in {Name(location)} does not open with the panel's backup password.");

    public static Error Unreachable(BackupLocation location, string reason) => new(
        UnreachableCode,
        $"The panel cannot reach {Name(location)}: {reason}");

    public static Error NoFolder(string folder) => new(
        NoFolderCode,
        $"There is no folder {folder} in the game data folder to back up.");

    public static Error Failed(BackupLocation location, string reason) => new(
        FailedCode,
        $"Backing up into {Name(location)} failed: {reason}");

    public static Error NoBackup(BackupLocation location, string id) => new(
        NoBackupCode,
        $"There is no backup {id} in {Name(location)}.");

    public static Error FolderThere(string folder) => new(
        FolderThereCode,
        $"There already is a folder {folder} in the game data folder. The panel puts a backup only into a new one.");

    public static Error NotRestored(BackupLocation location, string reason) => new(
        NotRestoredCode,
        $"Restoring from {Name(location)} failed: {reason}");

    public static Error NotForgotten(BackupLocation location, string reason) => new(
        NotForgottenCode,
        $"Forgetting old backups in {Name(location)} failed: {reason}");

    public static Error NotPruned(BackupLocation location, string reason) => new(
        NotPrunedCode,
        $"Deleting the data of forgotten backups in {Name(location)} failed: {reason}");

    public static Error NotChecked(BackupLocation location, string reason) => new(
        NotCheckedCode,
        $"Checking {Name(location)} failed: {reason}");

    private static string Name(BackupLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        return location.Name;
    }
}

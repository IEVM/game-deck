using GameDeck.Core.Activity;

namespace GameDeck.Ui.Accounts;

/// <summary>Says in words what an activity entry records.</summary>
public static class ActivityText
{
    public static string Describe(ActivityEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var text = entry.Action switch
        {
            ActivityAction.OwnerCreated => "Set up the panel and created the owner account",
            ActivityAction.SignedIn => "Signed in",
            ActivityAction.SignInFailed => $"Failed to sign in as {entry.SubjectName}",
            ActivityAction.LockedOut => $"Was refused: {entry.SubjectName} is locked after too many failed attempts",
            ActivityAction.PasswordChanged => "Changed their password",
            ActivityAction.TwoFactorEnabled => "Turned on two-factor authentication",
            ActivityAction.TwoFactorDisabled => "Turned off two-factor authentication",
            ActivityAction.RecoveryCodesCreated => "Created new recovery codes",
            ActivityAction.AccountCreated => $"Added {entry.SubjectName}",
            ActivityAction.PasswordReset => $"Reset the password of {entry.SubjectName}",
            ActivityAction.AccountDisabled => $"Disabled {entry.SubjectName}",
            ActivityAction.AccountEnabled => $"Enabled {entry.SubjectName}",
            ActivityAction.ServerAdopted => $"Added the server {entry.SubjectName}",
            ActivityAction.ServerRenamed => $"Renamed the server {entry.SubjectName}",
            ActivityAction.ServerRemoved => $"Removed the server {entry.SubjectName} from the panel",
            ActivityAction.ServerStarted => $"Started {entry.SubjectName}",
            ActivityAction.ServerStopped => $"Stopped {entry.SubjectName}",
            ActivityAction.ServerRestarted => $"Restarted {entry.SubjectName}",
            ActivityAction.ServerStartFailed => $"Could not start {entry.SubjectName}",
            ActivityAction.ServerStopFailed => $"Could not stop {entry.SubjectName}",
            ActivityAction.ServerRestartFailed => $"Could not restart {entry.SubjectName}",
            ActivityAction.PermissionsChanged => $"Changed what {entry.SubjectName} may do",
            ActivityAction.CapacityLimitsChanged => "Changed the RAM kept back from servers",
            ActivityAction.ServerMemoryPlanned => $"Changed the RAM planned for {entry.SubjectName}",
            ActivityAction.ServerGroupChanged => $"Changed the exclusive group of {entry.SubjectName}",
            ActivityAction.ServerGameChanged => $"Changed the game or data folder of {entry.SubjectName}",
            ActivityAction.CatalogUsed => $"Started using version {entry.SubjectName} of the game catalog",
            ActivityAction.UpdateRequested => $"Asked for an update to release {entry.SubjectName}",
            ActivityAction.UpdateInstalled => $"Installed release {entry.SubjectName}",
            ActivityAction.UpdateRolledBack => $"Went back to the previous release, as release {entry.SubjectName} did not start or did not work",
            ActivityAction.UpdateRefused => $"Refused to install release {entry.SubjectName}",
            ActivityAction.UpdateFailed => $"Could not install release {entry.SubjectName}",
            ActivityAction.UpdateScheduleChanged => "Changed when the panel updates itself",
            ActivityAction.CombinationAdded => $"Added the quick combination {entry.SubjectName}",
            ActivityAction.CombinationChanged => $"Changed the quick combination {entry.SubjectName}",
            ActivityAction.CombinationRemoved => $"Removed the quick combination {entry.SubjectName}",
            ActivityAction.CombinationSwitched => $"Switched to the quick combination {entry.SubjectName}",
            ActivityAction.CombinationSwitchFailed => $"Could not finish switching to the quick combination {entry.SubjectName}",
            ActivityAction.GameUpdated => $"Updated the game of {entry.SubjectName}",
            ActivityAction.GameUpdateFailed => $"Could not update the game of {entry.SubjectName}",
            ActivityAction.WorldRestored => $"Restored the world of {entry.SubjectName}",
            ActivityAction.WorldRestoreFailed => $"Could not restore the world of {entry.SubjectName}",
            ActivityAction.WorldUploaded => $"Replaced the world of {entry.SubjectName} with an upload",
            ActivityAction.WorldUploadFailed => $"Could not replace the world of {entry.SubjectName} with an upload",
            ActivityAction.BackupDestinationAdded => $"Added the backup destination {entry.SubjectName}",
            ActivityAction.BackupDestinationRenamed => $"Renamed the backup destination {entry.SubjectName}",
            ActivityAction.BackupDestinationKeyReplaced => $"Replaced the B2 key of the backup destination {entry.SubjectName}",
            ActivityAction.BackupDestinationPaused => $"Paused backups to {entry.SubjectName}",
            ActivityAction.BackupDestinationResumed => $"Resumed backups to {entry.SubjectName}",
            ActivityAction.BackupDestinationRemoved => $"Removed the backup destination {entry.SubjectName}; its backups stay",
            ActivityAction.BackupSettingsForgotten => "Forgot the backup settings the panel could not read",
            ActivityAction.ServerBackedUp => $"Backed up the world of {entry.SubjectName}",
            ActivityAction.ServerBackupFailed => $"Could not back up the world of {entry.SubjectName}",
            ActivityAction.BackupDownloaded => $"Downloaded a backup of the world of {entry.SubjectName}",
            ActivityAction.BackupRetentionChanged => "Changed which backups the destinations keep",
            ActivityAction.BackupsPruned => $"Deleted the data of forgotten backups in {entry.SubjectName}",
            ActivityAction.BackupPruneFailed => $"Could not delete the data of forgotten backups in {entry.SubjectName}",
            ActivityAction.BackupChecked => $"Checked the backup destination {entry.SubjectName}",
            ActivityAction.BackupCheckFailed => $"Found a problem in the backup destination {entry.SubjectName}",
            ActivityAction.ServerScheduleChanged => $"Changed the schedule of {entry.SubjectName}",
            ActivityAction.OldBackupFlagChanged => "Changed when a server's newest backup is said to be old",
            ActivityAction.PlayerLetIn => $"Added a player to the whitelist of {entry.SubjectName}",
            ActivityAction.OwnerReset => $"Reset the password and two-factor authentication of {entry.SubjectName}",
            _ => entry.Action.ToString(),
        };

        return entry.Details is { } details ? $"{text} ({details})" : text;
    }
}

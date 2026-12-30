using GameDeck.Core.Backups;

namespace GameDeck.Ui.GameData;

/// <summary>How the panel says why a backup was made and where it is.</summary>
public static class BackupText
{
    /// <summary>Why it was made, and in how many destinations, such as "By hand · in 2 destinations".</summary>
    public static string Of(WorldBackup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        var why = backup.Reason switch
        {
            BackupReason.ByHand => "By hand",
            BackupReason.BeforeUpdate => "Before an update",
            _ => "Scheduled",
        };
        return backup.Copies == 1 ? $"{why} · in 1 destination" : $"{why} · in {backup.Copies} destinations";
    }
}

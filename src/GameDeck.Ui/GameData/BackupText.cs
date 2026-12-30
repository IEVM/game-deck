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

    /// <summary>
    /// What the policy keeps of each server, as "the last 10 backups, and the newest of each
    /// of the last 14 days, 8 weeks and 12 months that have one".
    /// </summary>
    public static string Keeping(BackupRetention retention)
    {
        ArgumentNullException.ThrowIfNull(retention);
        List<string> periods = [];
        foreach (var (count, period) in new[] { (retention.Daily, "day"), (retention.Weekly, "week"), (retention.Monthly, "month") })
        {
            if (count > 0)
            {
                periods.Add(count == 1 ? $"1 {period}" : $"{count} {period}s");
            }
        }

        var last = retention.Last switch
        {
            0 => null,
            1 => "the last backup",
            var count => $"the last {count} backups",
        };
        var newest = periods.Count == 0 ? null : $"the newest of each of the last {List(periods)} that have one";
        return (last, newest) switch
        {
            ({ } both, { } and) => $"{both}, and {and}",
            _ => last ?? newest ?? "nothing",
        };
    }

    private static string List(List<string> parts) =>
        parts.Count == 1 ? parts[0] : $"{string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}";
}

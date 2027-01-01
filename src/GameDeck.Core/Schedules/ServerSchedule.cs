using System.Globalization;

namespace GameDeck.Core.Schedules;

/// <summary>
/// When the panel backs a server up, restarts it and updates its game on its own, on the
/// host's clock. Each is off, or daily at an hour; backups may also run every 6 or 12 hours
/// from that hour. There is no schedule until someone with the Configure permission sets one.
/// </summary>
/// <param name="BackupHour">The hour backups run at, or the first of the day's; null while off.</param>
/// <param name="BackupEvery">How many hours apart backups are: 24, 12 or 6.</param>
/// <param name="RestartHour">The hour the server is restarted at, if it runs; null while off.</param>
/// <param name="UpdateHour">The hour the server's game is updated at; null while off.</param>
public sealed record ServerSchedule(int? BackupHour, int BackupEvery, int? RestartHour, int? UpdateHour = null)
{
    /// <summary>How many hours apart backups may be.</summary>
    public static IReadOnlyList<int> BackupIntervals { get; } = [24, 12, 6];

    public static ServerSchedule Off { get; } = new(null, 24, null);

    public bool IsOff => BackupHour is null && RestartHour is null && UpdateHour is null;

    public bool IsValid =>
        BackupHour is null or (>= 0 and <= 23)
        && BackupIntervals.Contains(BackupEvery)
        && RestartHour is null or (>= 0 and <= 23)
        && UpdateHour is null or (>= 0 and <= 23);

    /// <summary>The hours of the day backups run at, in order; none while off.</summary>
    public IReadOnlyList<int> BackupHours => BackupHour is { } first
        ? [.. Enumerable.Range(0, 24 / BackupEvery).Select(slot => (first + (slot * BackupEvery)) % 24).Order()]
        : [];

    public override string ToString()
    {
        List<string> parts = [];
        if (BackupHour is { } backup)
        {
            parts.Add(BackupEvery == 24 ? $"backs up every day at {Hour(backup)}" : $"backs up every {BackupEvery} hours from {Hour(backup)}");
        }

        if (UpdateHour is { } update)
        {
            parts.Add($"updates the game every day at {Hour(update)}");
        }

        if (RestartHour is { } restart)
        {
            parts.Add($"restarts every day at {Hour(restart)}");
        }

        return parts.Count == 0 ? "off" : string.Join(", ", parts);
    }

    private static string Hour(int hour) => string.Create(CultureInfo.InvariantCulture, $"{hour:D2}:00");
}

using System.Globalization;

namespace GameDeck.Ui.GameData;

/// <summary>How the panel says when an undo point was made, and what restoring it does.</summary>
public static class WorldRestoreText
{
    /// <summary>When it was made, in the panel's time zone, such as "13 Dec 2026 10:00".</summary>
    public static string When(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>How long ago, roughly, such as "3 hours ago".</summary>
    public static string Ago(TimeSpan age) => age switch
    {
        _ when age < TimeSpan.FromMinutes(1) => "just now",
        _ when age < TimeSpan.FromHours(1) => Count((int)age.TotalMinutes, "minute"),
        _ when age < TimeSpan.FromDays(1) => Count((int)age.TotalHours, "hour"),
        _ => Count((int)age.TotalDays, "day"),
    };

    /// <summary>What restoring the undo point does, as the dialog that asks first says it.</summary>
    /// <param name="when">When the undo point was made, as <see cref="When"/> says it.</param>
    /// <param name="running">Whether the server runs.</param>
    public static string Confirm(string when, bool running) =>
        (running
            ? $"Everyone playing on it is disconnected until it is back. The panel will stop it, put back the world from {when} and start it again."
            : $"It stays off. The panel will put back the world from {when}.")
        + " The world there now becomes an undo point, so this can be undone too.";

    private static string Count(int number, string unit) => number == 1 ? $"1 {unit} ago" : $"{number} {unit}s ago";
}

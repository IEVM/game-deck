namespace GameDeck.Core;

/// <summary>Hours on the host's clock, for the jobs that run at one.</summary>
internal static class HostClock
{
    /// <summary>
    /// The hour a job set for <paramref name="hour"/> runs at on that day: the hour itself,
    /// or the hour after on the night the clocks go forward over all of it, as that hour
    /// never comes then.
    /// </summary>
    public static int RunHourOn(this TimeZoneInfo zone, DateOnly day, int hour) =>
        // Its last minute: a clock that skips only part of the hour still shows the rest.
        zone.IsInvalidTime(day.ToDateTime(new TimeOnly(hour, 59))) ? hour + 1 : hour;
}

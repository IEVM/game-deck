using System.Globalization;

namespace GameDeck.Core.Updates;

/// <summary>
/// When the panel looks for new releases and installs them on its own, which it does not
/// until the owner says so. It checks every hour, and if it may install, it asks the
/// updater for a newer release once a day, in the hour given, on the host's clock.
/// </summary>
public sealed record UpdateSchedule(bool Checks, bool Installs, int InstallHour)
{
    /// <summary>Neither; and at four in the morning once installing is turned on.</summary>
    public static UpdateSchedule Off { get; } = new(false, false, 4);

    /// <summary>Installing needs checking, and the hour is one of the day's.</summary>
    public bool IsValid => InstallHour is >= 0 and <= 23 && (Checks || !Installs);

    public override string ToString() => (Checks, Installs) switch
    {
        (false, _) => "off",
        (true, false) => "checks every hour",
        _ => string.Create(CultureInfo.InvariantCulture, $"checks every hour, installs at {InstallHour:D2}:00"),
    };
}

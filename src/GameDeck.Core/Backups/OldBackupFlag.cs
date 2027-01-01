using System.Globalization;

namespace GameDeck.Core.Backups;

/// <summary>
/// When a server's card says its newest backup is old: once it is more than
/// <paramref name="Days"/> days old, or never, if <paramref name="Days"/> is null.
/// </summary>
public sealed record OldBackupFlag(int? Days)
{
    /// <summary>The most days there may be: a year.</summary>
    public const int Most = 365;

    /// <summary>After a week.</summary>
    public static OldBackupFlag Default { get; } = new(7);

    /// <summary>No card says so.</summary>
    public static OldBackupFlag Off { get; } = new((int?)null);

    /// <summary>Off, or from 1 to <see cref="Most"/> days.</summary>
    public bool IsValid => Days is null or (>= 1 and <= Most);

    public override string ToString() => Days switch
    {
        null => "off",
        1 => "after 1 day",
        var days => string.Create(CultureInfo.InvariantCulture, $"after {days} days"),
    };
}

using System.Globalization;

namespace GameDeck.Core.Backups;

/// <summary>
/// Which backups of a server each destination keeps, as restic's forget does: the
/// <paramref name="Last"/> newest, and the newest of each of the <paramref name="Daily"/>
/// days, <paramref name="Weekly"/> weeks and <paramref name="Monthly"/> months, counted back
/// from the newest, that have a backup, in UTC. A backup any of them keeps stays. While a
/// count is not used up, the oldest backup counts for it too, so the history reaches as far
/// back as there are backups. The others are forgotten, and their data deleted when the
/// repository is next pruned.
/// </summary>
public sealed record BackupRetention(int Last, int Daily, int Weekly, int Monthly)
{
    /// <summary>The most of each kind there may be.</summary>
    public const int Most = 1000;

    /// <summary>The last 10, and the newest of each of 14 days, 8 weeks and 12 months: about a year.</summary>
    public static BackupRetention Default { get; } = new(10, 14, 8, 12);

    /// <summary>Each from 0 to <see cref="Most"/>, and at least one above 0, so some backup stays.</summary>
    public bool IsValid =>
        Last is >= 0 and <= Most && Daily is >= 0 and <= Most && Weekly is >= 0 and <= Most && Monthly is >= 0 and <= Most
        && Last + Daily + Weekly + Monthly > 0;

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"last {Last}, daily {Daily}, weekly {Weekly}, monthly {Monthly}");
}

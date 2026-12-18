namespace GameDeck.Core.Usage;

/// <summary>
/// A stretch of the usage history to chart, up to the last minute kept, cut into steps
/// short enough to show what happened and few enough to draw.
/// </summary>
/// <param name="Length">How far back it goes.</param>
/// <param name="Step">How long each step is; each combines the minutes in it.</param>
public sealed record UsageRange(TimeSpan Length, TimeSpan Step)
{
    public static readonly UsageRange Hour = new(TimeSpan.FromHours(1), TimeSpan.FromMinutes(1));

    public static readonly UsageRange Day = new(TimeSpan.FromDays(1), TimeSpan.FromMinutes(5));

    public static readonly UsageRange Week = new(TimeSpan.FromDays(7), TimeSpan.FromMinutes(30));

    /// <summary>All the history keeps.</summary>
    public static readonly UsageRange Month = new(UsageRecorder.Kept, TimeSpan.FromHours(2));

    /// <summary>How many steps it has.</summary>
    public int Steps => (int)(Length / Step);
}

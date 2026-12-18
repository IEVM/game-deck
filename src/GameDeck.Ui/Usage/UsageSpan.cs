using System.Globalization;
using GameDeck.Core.Usage;

namespace GameDeck.Ui.Usage;

/// <summary>
/// What the usage charts can show: the sampler's live minutes, or a range of the history,
/// each with time labels that suit its length.
/// </summary>
/// <param name="Label">What the choice is called.</param>
/// <param name="Range">The range of the history; null for the live minutes.</param>
/// <param name="TimeLabelFormat">How the time axis is labelled.</param>
/// <param name="TimeLabelSpacing">How far apart its labels are.</param>
/// <param name="TooltipTimeFormat">How a point's time is written when pointed at.</param>
public sealed record UsageSpan(string Label, UsageRange? Range, string TimeLabelFormat, TimeSpan TimeLabelSpacing, string TooltipTimeFormat)
{
    public static readonly UsageSpan Live = new(
        $"{UsageSampler.Kept.TotalMinutes.ToString("0", CultureInfo.InvariantCulture)} min", null, "HH:mm", TimeSpan.FromMinutes(2), "HH:mm:ss");

    public static readonly UsageSpan Hour = new("1 h", UsageRange.Hour, "HH:mm", TimeSpan.FromMinutes(10), "HH:mm");

    public static readonly UsageSpan Day = new("24 h", UsageRange.Day, "HH:mm", TimeSpan.FromHours(4), "HH:mm");

    public static readonly UsageSpan Week = new("7 d", UsageRange.Week, "ddd", TimeSpan.FromDays(1), "ddd HH:mm");

    public static readonly UsageSpan Month = new("30 d", UsageRange.Month, "d MMM", TimeSpan.FromDays(5), "d MMM HH:mm");

    /// <summary>The choices, shortest first.</summary>
    public static IReadOnlyList<UsageSpan> All { get; } = [Live, Hour, Day, Week, Month];
}

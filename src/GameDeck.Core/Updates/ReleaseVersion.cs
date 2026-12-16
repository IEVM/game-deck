using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace GameDeck.Core.Updates;

/// <summary>
/// A release's number: the day it was released and which release of that day it was, such
/// as 2026.12.16.1 (see ADR 0006). A later release has a greater number.
/// </summary>
public sealed partial record ReleaseVersion : IComparable<ReleaseVersion>
{
    private ReleaseVersion(int year, int month, int day, int number)
    {
        Year = year;
        Month = month;
        Day = day;
        Number = number;
    }

    public int Year { get; }

    public int Month { get; }

    public int Day { get; }

    /// <summary>Which release of the day it is, from 1.</summary>
    public int Number { get; }

    /// <summary>Reads a release's number in the form the release job gives it, and nothing else.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, [NotNullWhen(true)] out ReleaseVersion? version)
    {
        version = null;
        if (text is null || Format().Match(text) is not { Success: true } match)
        {
            return false;
        }

        version = new ReleaseVersion(Part(1), Part(2), Part(3), Part(4));
        return true;

        int Part(int group) => int.Parse(match.Groups[group].ValueSpan, CultureInfo.InvariantCulture);
    }

    public int CompareTo(ReleaseVersion? other) =>
        other is null ? 1 : (Year, Month, Day, Number).CompareTo((other.Year, other.Month, other.Day, other.Number));

    public static bool operator <(ReleaseVersion left, ReleaseVersion right) => Compare(left, right) < 0;

    public static bool operator <=(ReleaseVersion left, ReleaseVersion right) => Compare(left, right) <= 0;

    public static bool operator >(ReleaseVersion left, ReleaseVersion right) => Compare(left, right) > 0;

    public static bool operator >=(ReleaseVersion left, ReleaseVersion right) => Compare(left, right) >= 0;

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Year:D4}.{Month:D2}.{Day:D2}.{Number}");

    private static int Compare(ReleaseVersion? left, ReleaseVersion? right) =>
        left is null ? (right is null ? 0 : -1) : left.CompareTo(right);

    // The same as updater.sh accepts; at most six digits for the number, so it fits an int.
    [GeneratedRegex("^([0-9]{4})\\.([0-9]{2})\\.([0-9]{2})\\.([1-9][0-9]{0,5})\\z")]
    private static partial Regex Format();
}

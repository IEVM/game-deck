using System.Globalization;

namespace GameDeck.Ui.Usage;

/// <summary>How pages write what is used.</summary>
public static class UsageText
{
    /// <summary>A percentage, with one decimal below 10 so small shares do not read as none: "2.5 %", "31 %".</summary>
    public static string Percent(double percent)
    {
        var rounded = Math.Round(percent, 1, MidpointRounding.AwayFromZero);
        return rounded is > 0 and < 10
            ? string.Create(CultureInfo.InvariantCulture, $"{rounded:0.0} %")
            : string.Create(CultureInfo.InvariantCulture, $"{rounded:0} %");
    }

    /// <summary>A load average: "2.5", "0.08".</summary>
    public static string Load(double load) => load.ToString("0.##", CultureInfo.InvariantCulture);
}

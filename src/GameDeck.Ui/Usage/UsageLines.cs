using GameDeck.Core.Servers;

namespace GameDeck.Ui.Usage;

/// <summary>A point on a chart; a null value leaves a gap, where nothing was measured.</summary>
/// <param name="At">When, on the host's clock.</param>
/// <param name="Value">GiB of RAM or percent of the CPU.</param>
public readonly record struct UsagePoint(DateTime At, double? Value);

/// <summary>The line of the host or of a server on a chart.</summary>
public sealed record UsageLine(string Name, string Colour, IReadOnlyList<UsagePoint> Points);

/// <summary>
/// The lines of the RAM and CPU charts: the whole host first, then a line for each server
/// that ran meanwhile, in the order the servers are listed. A server leaves a gap while it
/// was not running, and every line leaves one where nothing was measured, so nothing is
/// drawn that was not.
/// </summary>
/// <param name="Memory">The RAM in use, in GiB.</param>
/// <param name="Cpu">The share of the host's CPU, in percent.</param>
public sealed record UsageLines(IReadOnlyList<UsageLine> Memory, IReadOnlyList<UsageLine> Cpu)
{
    /// <summary>The host's line, named so no server is likely to share it.</summary>
    public const string HostName = "Whole host";

    public const string OthersName = "Other servers";

    public static UsageLines From(IReadOnlyList<UsageMoment> moments, IReadOnlyList<ServerSummary> servers, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(moments);
        ArgumentNullException.ThrowIfNull(servers);

        var times = moments.Select(moment => TimeZoneInfo.ConvertTime(moment.At, zone).DateTime).ToList();
        var ran = servers.Where(server => moments.Any(moment => moment.Servers.ContainsKey(server.Id))).ToList();

        // A colour stays with its server; past the last, the rest share one line.
        var named = ran.Count > GameDeckTheme.ChartColours.Count ? ran[..(GameDeckTheme.ChartColours.Count - 1)] : ran;
        var others = ran[named.Count..];

        List<UsageLine> Lines(Func<UsageAmounts, double?> value)
        {
            UsageLine Line(string name, string colour, Func<UsageMoment, double?> pick) =>
                new(name, colour, [.. moments.Select((moment, index) => new UsagePoint(times[index], pick(moment)))]);

            var lines = new List<UsageLine> { Line(HostName, GameDeckTheme.ChartWholeColour, moment => moment.Host is { } host ? value(host) : null) };
            lines.AddRange(named.Select((each, index) => Line(
                each.Name,
                GameDeckTheme.ChartColours[index],
                moment => moment.Servers.TryGetValue(each.Id, out var used) ? value(used) : null)));

            if (others.Count > 0)
            {
                lines.Add(Line(OthersName, GameDeckTheme.ChartRestColour, moment => Sum(others, moment, value)));
            }

            return lines;
        }

        return new(Lines(used => used.Memory / BytesPerGibibyte), Lines(used => used.Cpu));
    }

    /// <summary>What the servers used together; unknown while none ran or one's figure is not known.</summary>
    private static double? Sum(IReadOnlyList<ServerSummary> servers, UsageMoment moment, Func<UsageAmounts, double?> value)
    {
        var values = servers
            .Where(server => moment.Servers.ContainsKey(server.Id))
            .Select(server => value(moment.Servers[server.Id]))
            .ToList();
        return values.Count == 0 || values.Contains(null) ? null : values.Sum();
    }

    private const double BytesPerGibibyte = 1024 * 1024 * 1024;
}

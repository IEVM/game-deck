using GameDeck.Core;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;

namespace GameDeck.Ui.Usage;

/// <summary>A point on a live chart; a null value leaves a gap, where nothing was measured.</summary>
/// <param name="At">When, on the host's clock.</param>
/// <param name="Value">GiB of RAM or percent of the CPU.</param>
public readonly record struct UsagePoint(DateTime At, double? Value);

/// <summary>The line of the host or of a server on a live chart.</summary>
public sealed record UsageLine(string Name, string Colour, IReadOnlyList<UsagePoint> Points);

/// <summary>
/// The lines of the live RAM and CPU charts, from the sampler's recent samples: the whole
/// host first, then a line for each server that ran meanwhile, in the order the servers
/// are listed. A server leaves a gap while it was not running, and every line leaves one
/// where its reading failed, so nothing is drawn that was not measured.
/// </summary>
/// <param name="Memory">The RAM in use, in GiB.</param>
/// <param name="Cpu">The share of the host's CPU, in percent.</param>
/// <param name="HostMemory">The RAM the host has, in GiB; null if it could not be read.</param>
public sealed record UsageLines(IReadOnlyList<UsageLine> Memory, IReadOnlyList<UsageLine> Cpu, double? HostMemory)
{
    /// <summary>The host's line, named so no server is likely to share it.</summary>
    public const string HostName = "Whole host";

    public const string OthersName = "Other servers";

    public static UsageLines From(IReadOnlyList<UsageSample> samples, IReadOnlyList<ServerSummary> servers, TimeZoneInfo zone)
    {
        var times = samples.Select(sample => TimeZoneInfo.ConvertTime(sample.At, zone).DateTime).ToList();
        var ran = servers.Where(server => samples.Any(sample => sample.Servers.ContainsKey(server.Id))).ToList();

        // A colour stays with its server; past the last, the rest share one line.
        var named = ran.Count > GameDeckTheme.ChartColours.Count ? ran[..(GameDeckTheme.ChartColours.Count - 1)] : ran;
        var others = ran[named.Count..];

        List<UsageLine> Lines(Func<HostSample, double?> host, Func<ServerSample, double?> server)
        {
            UsageLine Line(string name, string colour, Func<UsageSample, double?> value) =>
                new(name, colour, [.. samples.Select((sample, index) => new UsagePoint(times[index], value(sample)))]);

            var lines = new List<UsageLine> { Line(HostName, GameDeckTheme.ChartWholeColour, sample => sample.Host is { } read ? host(read) : null) };
            lines.AddRange(named.Select((each, index) => Line(
                each.Name,
                GameDeckTheme.ChartColours[index],
                sample => sample.Servers.GetValueOrDefault(each.Id) is { } used ? server(used) : null)));

            if (others.Count > 0)
            {
                lines.Add(Line(OthersName, GameDeckTheme.ChartRestColour, sample => Sum(others, sample, server)));
            }

            return lines;
        }

        var latest = samples.LastOrDefault(sample => sample.Host is not null)?.Host;
        return new(
            Lines(host => Gibibytes(host.MemoryUsed), server => Gibibytes(server.Memory)),
            Lines(host => host.CpuPercent, server => server.CpuPercent),
            latest is null ? null : Gibibytes(latest.Memory));
    }

    /// <summary>What the servers used together; unknown while none ran or one's reading is not in yet.</summary>
    private static double? Sum(IReadOnlyList<ServerSummary> servers, UsageSample sample, Func<ServerSample, double?> value)
    {
        var running = servers.Select(server => sample.Servers.GetValueOrDefault(server.Id)).OfType<ServerSample>().ToList();
        var values = running.Select(value).ToList();
        return running.Count == 0 || values.Contains(null) ? null : values.Sum();
    }

    private static double Gibibytes(MemorySize memory) => (double)memory.Gibibytes;
}

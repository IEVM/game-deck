using System.Globalization;
using GameDeck.Core;
using GameDeck.Core.Usage;

namespace GameDeck.Infrastructure.Usage;

/// <summary>
/// Reads the host from Linux's /proc. Inside a container these files still describe the
/// whole host, so the panel needs no mount for them.
/// </summary>
/// <param name="time">Says when a reading was taken.</param>
/// <param name="root">Where /proc is; another folder for tests.</param>
public sealed class ProcHostUsageReader(TimeProvider time, string root = ProcHostUsageReader.Proc) : IHostUsageReader
{
    public const string Proc = "/proc";

    // Linux counts CPU time in /proc/stat in hundredths of a second, on every machine.
    private const long TicksPerCpuTick = TimeSpan.TicksPerMillisecond * 10;

    public async Task<HostUsage> ReadAsync(CancellationToken cancellationToken = default)
    {
        var readAt = time.GetUtcNow();
        var memory = ParseMemory(await ReadAsync("meminfo", cancellationToken));
        var cpu = ParseCpu(await ReadAsync("stat", cancellationToken));
        var cpuWait = await ReadPressureAsync("cpu", cancellationToken);
        var memoryWait = await ReadPressureAsync("memory", cancellationToken);
        var load = ParseLoad(await ReadAsync("loadavg", cancellationToken));

        return new HostUsage(
            readAt,
            memory.Total,
            memory.Used,
            memory.SwapUsed,
            cpu.Cores,
            cpu.Time,
            cpu.Busy,
            cpuWait,
            memoryWait,
            load);
    }

    private Task<string> ReadAsync(string file, CancellationToken cancellationToken) =>
        File.ReadAllTextAsync(Path.Combine(root, file), cancellationToken);

    /// <summary>
    /// How long at least one task waited, from the "some" line of a file in /proc/pressure;
    /// null when the kernel does not count it, as on kernels built or started without it.
    /// </summary>
    private async Task<TimeSpan?> ReadPressureAsync(string resource, CancellationToken cancellationToken)
    {
        string text;
        try
        {
            text = await ReadAsync(Path.Combine("pressure", resource), cancellationToken);
        }
        catch (IOException)
        {
            // Without pressure counting the files are missing, or there and unreadable.
            return null;
        }

        // some avg10=1.50 avg60=0.80 avg300=0.20 total=123456789, the total in microseconds.
        var some = Lines(text).FirstOrDefault(line => line.StartsWith("some ", StringComparison.Ordinal))
            ?? throw Unreadable($"pressure/{resource}");
        var total = some.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(field => field.StartsWith("total=", StringComparison.Ordinal))
            ?? throw Unreadable($"pressure/{resource}");
        return TimeSpan.FromMicroseconds(long.Parse(total["total=".Length..], CultureInfo.InvariantCulture));
    }

    private static (MemorySize Total, MemorySize Used, MemorySize SwapUsed) ParseMemory(string meminfo)
    {
        // MemTotal:       32768000 kB
        var values = new Dictionary<string, MemorySize>(StringComparer.Ordinal);
        foreach (var line in Lines(meminfo))
        {
            var fields = line.Split([':', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (fields is [var name, var kibibytes, "kB"])
            {
                values[name] = new MemorySize(checked(long.Parse(kibibytes, CultureInfo.InvariantCulture) * 1024));
            }
        }

        MemorySize Value(string name) => values.TryGetValue(name, out var value) ? value : throw Unreadable("meminfo");

        var total = Value("MemTotal");
        return (total, total - Value("MemAvailable"), Value("SwapTotal") - Value("SwapFree"));
    }

    private static (int Cores, TimeSpan Time, TimeSpan Busy) ParseCpu(string stat)
    {
        // cpu  user nice system idle iowait irq softirq steal guest guest_nice, for all cores
        // together, then a line like it for each core: cpu0, cpu1 and on.
        var lines = Lines(stat).Where(line => line.StartsWith("cpu", StringComparison.Ordinal)).ToList();
        var all = lines.FirstOrDefault(line => line.StartsWith("cpu ", StringComparison.Ordinal)) ?? throw Unreadable("stat");
        var ticks = all.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(field => long.Parse(field, CultureInfo.InvariantCulture))
            .ToList();
        if (ticks.Count < 8)
        {
            throw Unreadable("stat");
        }

        // Guest time is counted in user time already.
        var total = ticks.Take(8).Sum();
        var idle = ticks[3] + ticks[4];
        return (lines.Count - 1, CpuTime(total), CpuTime(total - idle));
    }

    private static TimeSpan CpuTime(long ticks) => TimeSpan.FromTicks(checked(ticks * TicksPerCpuTick));

    private static double ParseLoad(string loadavg)
    {
        // 0.52 0.58 0.59 1/389 12345
        var first = loadavg.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? throw Unreadable("loadavg");
        return double.Parse(first, CultureInfo.InvariantCulture);
    }

    private static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static InvalidDataException Unreadable(string file) => new($"/proc/{file} does not read as Linux writes it.");
}

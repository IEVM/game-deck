using GameDeck.Core.Servers;

namespace GameDeck.Core.Usage;

/// <summary>
/// Sums samples up into minutes, for the host and for each server that ran, and for what
/// the host used besides the servers, from the samples in which Docker answered. A sample
/// covers the time since the sample before, at most <see cref="UsageSampler.Interval"/>,
/// the longest the sampler waits; the first covers that much too. It counts whole towards
/// the minute it was taken in. A reading that is not there, such as the CPU a server used
/// in the sample after it started, covers nothing.
/// </summary>
public sealed class UsageMinutes
{
    private DateTimeOffset? _minute;
    private DateTimeOffset? _lastAt;
    private Totals _host = new();
    private Figure _rest;
    private Dictionary<ServerId, Totals> _servers = [];

    /// <summary>Adds a sample; returns the minute it ends, if it is the first of a new one.</summary>
    public IReadOnlyList<UsageMinute> Add(UsageSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);

        var minute = StartOfMinute(sample.At);
        IReadOnlyList<UsageMinute> ended = _minute is { } open && open != minute ? End(open) : [];
        _minute = minute;

        var covered = _lastAt is { } last && sample.At > last
            ? TimeSpan.FromTicks(Math.Min((sample.At - last).Ticks, UsageSampler.Interval.Ticks))
            : UsageSampler.Interval;
        _lastAt = sample.At;

        if (sample.Host is { } host)
        {
            _host.Add(host.MemoryUsed.Bytes, host.CpuPercent, covered);

            // Without Docker the servers' RAM would count as the rest. Docker counts some of
            // a server's cache that the host does not, so the difference can fall below zero.
            if (sample.ServersRead)
            {
                var servers = sample.Servers.Values.Sum(server => (double)server.Memory.Bytes);
                _rest.Add(Math.Max(0, host.MemoryUsed.Bytes - servers), covered);
            }
        }

        foreach (var (server, used) in sample.Servers)
        {
            if (!_servers.TryGetValue(server, out var totals))
            {
                _servers[server] = totals = new Totals();
            }

            totals.Add(used.Memory.Bytes, used.CpuPercent, covered);
        }

        return ended;
    }

    private List<UsageMinute> End(DateTimeOffset minute)
    {
        var ended = new List<UsageMinute>();
        if (_host.Summary(minute, null) is { } host)
        {
            ended.Add(host with { Rest = _rest.Summary });
        }

        ended.AddRange(_servers.Select(each => each.Value.Summary(minute, each.Key)).OfType<UsageMinute>());

        _host = new Totals();
        _rest = default;
        _servers = [];
        return ended;
    }

    private static DateTimeOffset StartOfMinute(DateTimeOffset at)
    {
        var utc = at.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMinute), TimeSpan.Zero);
    }

    /// <summary>The readings of one figure so far: their sum weighted by time, the time and the peak.</summary>
    private struct Figure
    {
        private double _weighted;
        private double _peak;
        private TimeSpan _covered;

        public void Add(double value, TimeSpan covered)
        {
            _peak = _covered == TimeSpan.Zero ? value : Math.Max(_peak, value);
            _weighted += value * covered.TotalSeconds;
            _covered += covered;
        }

        public readonly UsageFigure? Summary =>
            _covered == TimeSpan.Zero ? null : new UsageFigure(_weighted / _covered.TotalSeconds, _peak, _covered);
    }

    private sealed class Totals
    {
        private Figure _memory;
        private Figure _cpu;

        public void Add(long memory, double? cpu, TimeSpan covered)
        {
            _memory.Add(memory, covered);
            if (cpu is { } percent)
            {
                _cpu.Add(percent, covered);
            }
        }

        public UsageMinute? Summary(DateTimeOffset minute, ServerId? server) =>
            _memory.Summary is { } memory ? new UsageMinute(minute, server, memory, _cpu.Summary) : null;
    }
}

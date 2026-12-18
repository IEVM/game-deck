using GameDeck.Core;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;

namespace GameDeck.Playground.Usage;

/// <summary>
/// Thirty days of made-up usage history before the playground starts, so its history charts
/// have something to show. Minecraft runs all along, busiest in the evenings; Valheim ran
/// until three days ago, when Enshrouded, which shares its exclusive group, took over;
/// Palworld had a weekend. Everything else on the host uses about 4.6 GiB, which the RAM
/// plan measures as its baseline. The panel was stopped for two hours five days ago, which
/// the charts show as a gap. Only a minute for each step of the ranges is made up, which is
/// all a chart needs, as each step combines whatever minutes it has.
/// </summary>
internal static class SampleHistory
{
    public static async Task CreateAsync(IServiceProvider services)
    {
        var history = services.GetRequiredService<IUsageHistory>();
        var servers = (await services.GetRequiredService<IServerStore>().ListAsync()).ToDictionary(server => server.ContainerName, server => server.Id);
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var end = new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerMinute), TimeSpan.Zero);
        var random = new Random(7);

        var minutes = new List<UsageMinute>();
        for (var at = end - UsageRecorder.Kept; at < end; at += Spacing(end - at))
        {
            var ago = end - at;
            if (ago > TimeSpan.FromDays(5) && ago <= TimeSpan.FromDays(5) + TimeSpan.FromHours(2))
            {
                continue;
            }

            // Busiest from 18:00 to 23:00 UTC, quiet at night.
            var evening = Math.Max(0, Math.Sin((at.Hour - 13) / 24.0 * 2 * Math.PI));
            var running = new List<(string Container, double Gibibytes, double Cpu)>
            {
                ("minecraft", 4 + (1.5 * evening), 4 + (18 * evening)),
            };
            if (ago < TimeSpan.FromDays(3))
            {
                running.Add(("enshrouded", 11 + (2 * evening), 20 + (10 * evening)));
            }
            else
            {
                running.Add(("valheim", 2.6 + (0.6 * evening), 6 + (8 * evening)));
            }

            if (ago > TimeSpan.FromDays(10) && ago < TimeSpan.FromDays(12))
            {
                running.Add(("palworld", 9 + (2 * evening), 12 + (10 * evening)));
            }

            var jitter = 0.9 + (random.NextDouble() * 0.2);
            var spike = random.NextDouble() < 0.02 ? 2.5 : 1.2;
            foreach (var (container, gibibytes, cpu) in running)
            {
                minutes.Add(Minute(at, servers[container], gibibytes * jitter, cpu * jitter, spike));
            }

            var rest = 4.6 * jitter;
            minutes.Add(Minute(
                at,
                null,
                rest + (running.Sum(each => each.Gibibytes) * jitter),
                3 + (running.Sum(each => each.Cpu) * jitter),
                spike) with
            { Rest = Memory(rest, spike) });
        }

        await history.AddAsync(minutes);
    }

    /// <summary>A minute for each step of the shortest range that shows it: every minute of the last hour, then every 5th, 30th and 120th.</summary>
    private static TimeSpan Spacing(TimeSpan ago) =>
        ago <= UsageRange.Hour.Length ? UsageRange.Hour.Step
        : ago <= UsageRange.Day.Length ? UsageRange.Day.Step
        : ago <= UsageRange.Week.Length ? UsageRange.Week.Step
        : UsageRange.Month.Step;

    private static UsageMinute Minute(DateTimeOffset at, ServerId? server, double gibibytes, double cpu, double spike) => new(
        at,
        server,
        Memory(gibibytes, spike),
        new UsageFigure(cpu, Math.Min(100, cpu * spike), TimeSpan.FromMinutes(1)));

    // RAM rises less than CPU in a spike, and the host's stays within its 32 GiB.
    private static UsageFigure Memory(double gibibytes, double spike)
    {
        var memory = MemorySize.FromGibibytes((decimal)gibibytes).Bytes;
        return new UsageFigure(memory, memory * Math.Min(spike, 1.1), TimeSpan.FromMinutes(1));
    }
}

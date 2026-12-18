using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Usage;

public sealed class UsageRecorderTests : IAsyncLifetime
{
    private static readonly DateTimeOffset _start = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private TestServices _services = null!;
    private Actor? _owner;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IUsageHistory History => _services.Provider.GetRequiredService<IUsageHistory>();

    public async ValueTask InitializeAsync() => _services = await TestServices.StartAsync();

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Keeps_a_minute_for_the_host_and_each_running_server_once_it_has_ended()
    {
        var minecraft = await AddServerAsync("minecraft", ContainerState.Running);
        await AddServerAsync("valheim", ContainerState.Exited);
        Start();

        // An interval at a time, each sample taken before the clock moves on, so each is on time.
        var sampler = _services.Provider.GetRequiredService<UsageSampler>();
        await Eventually.TrueAsync(() => sampler.Recent.Count == 1);
        for (var taken = 2; taken <= 7; taken++)
        {
            _services.Time.Advance(UsageSampler.Interval);
            await Eventually.TrueAsync(() => sampler.Recent.Count == taken);
        }

        var minutes = await MinutesAsync(count: 2);
        minutes.Select(minute => minute.Minute).ShouldAllBe(minute => minute == _start);
        minutes.Select(minute => minute.Server).ShouldBe([null, minecraft], ignoreOrder: true);

        var server = minutes.Single(minute => minute.Server == minecraft);
        server.Memory.Average.ShouldBe(MemorySize.FromGibibytes(6).Bytes);
        server.Memory.Covered.ShouldBe(TimeSpan.FromMinutes(1));

        // 2 of the host's 8 cores; the first sample has no rate yet.
        server.Cpu.ShouldNotBeNull().Average.ShouldBe(25, tolerance: 1e-9);
        server.Cpu.Value.Covered.ShouldBe(TimeSpan.FromMinutes(1) - UsageSampler.Interval);
    }

    [Fact]
    public async Task Deletes_minutes_older_than_it_keeps_about_once_an_hour()
    {
        await History.AddAsync([Minute(_start - UsageRecorder.Kept - TimeSpan.FromMinutes(1)), Minute(_start - TimeSpan.FromDays(29))], Cancellation);
        Start();

        // The first minute to end deletes what is too old. Without servers, a minute is the host's alone.
        _services.Time.Advance(TimeSpan.FromMinutes(1));
        await MinutesAsync(count: 1);
        (await History.ListAsync(DateTimeOffset.MinValue, Cancellation)).Select(minute => minute.Minute)
            .ShouldBe([_start - TimeSpan.FromDays(29), _start]);

        // Not again within the hour.
        var tooOld = _start + TimeSpan.FromMinutes(1) - UsageRecorder.Kept - TimeSpan.FromMinutes(1);
        await History.AddAsync([Minute(tooOld)], Cancellation);
        _services.Time.Advance(UsageRecorder.PruneInterval - TimeSpan.FromMinutes(2));
        await MinutesAsync(count: 2);
        (await History.ListAsync(DateTimeOffset.MinValue, Cancellation)).ShouldContain(minute => minute.Minute == tooOld);

        _services.Time.Advance(TimeSpan.FromMinutes(2));
        await MinutesAsync(count: 3);
        (await History.ListAsync(DateTimeOffset.MinValue, Cancellation)).ShouldNotContain(minute => minute.Minute == tooOld);
    }

    private void Start()
    {
        _services.StartUsageRecorder();
        _services.StartUsageSampler();
    }

    /// <summary>Waits until this many minutes are kept since the start, and returns them.</summary>
    private async Task<IReadOnlyList<UsageMinute>> MinutesAsync(int count)
    {
        IReadOnlyList<UsageMinute> minutes = [];
        await Eventually.TrueAsync(async () => (minutes = await History.ListAsync(_start, Cancellation)).Count >= count);
        minutes.Count.ShouldBe(count);
        return minutes;
    }

    private static UsageMinute Minute(DateTimeOffset at) =>
        new(at, null, new UsageFigure(1, 1, TimeSpan.FromMinutes(1)), null);

    private async Task<ServerId> AddServerAsync(string containerName, ContainerState state)
    {
        _services.Containers.Add(new SimulatedContainer(containerName, "gamedeck/simulated-game:1")
        {
            State = state,
            Memory = MemorySize.FromGibibytes(6),
            Cpu = 2,
        });

        var owner = _owner ??= await _services.CreateOwnerAsync();
        await using var scope = _services.CreateScope();
        var adopted = await scope.ServiceProvider.GetRequiredService<ServerManagement>()
            .AdoptAsync(owner, containerName, containerName, Cancellation);
        return adopted.Value.Id;
    }
}

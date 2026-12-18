using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.Usage;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Usage;

public sealed class UsageSamplerTests : IAsyncLifetime
{
    private static readonly DateTimeOffset _start = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private readonly CancellationTokenSource _running = new();
    private TestServices _services = null!;
    private Task _sampling = Task.CompletedTask;
    private Actor? _owner;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private UsageSampler Sampler => _services.Provider.GetRequiredService<UsageSampler>();

    public async ValueTask InitializeAsync() => _services = await TestServices.StartAsync();

    public async ValueTask DisposeAsync()
    {
        await _running.CancelAsync();
        await _sampling;
        _running.Dispose();
        await _services.DisposeAsync();
    }

    [Fact]
    public async Task Samples_at_once_and_then_every_interval_while_nobody_watches()
    {
        Start();
        (await SampleAsync(1)).At.ShouldBe(_start);

        await AdvanceStepwiseAsync(UsageSampler.Interval);

        (await SampleAsync(2)).At.ShouldBe(_start + UsageSampler.Interval);
    }

    [Fact]
    public async Task Samples_more_often_while_someone_watches()
    {
        Start();
        await SampleAsync(1);

        using (Sampler.Watch())
        {
            _services.Time.Advance(UsageSampler.WatchedInterval);
            (await SampleAsync(2)).At.ShouldBe(_start + UsageSampler.WatchedInterval);
            _services.Time.Advance(UsageSampler.WatchedInterval);
            (await SampleAsync(3)).At.ShouldBe(_start + (2 * UsageSampler.WatchedInterval));
        }

        await AdvanceStepwiseAsync(UsageSampler.Interval);
        (await SampleAsync(4)).At.ShouldBe(_start + (2 * UsageSampler.WatchedInterval) + UsageSampler.Interval);
    }

    [Fact]
    public async Task The_first_to_watch_does_not_wait_out_a_long_interval()
    {
        Start();
        await SampleAsync(1);
        _services.Time.Advance(TimeSpan.FromSeconds(5));

        using var watching = Sampler.Watch();

        (await SampleAsync(2)).At.ShouldBe(_start + TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Watching_twice_watches_until_both_have_stopped()
    {
        Start();
        await SampleAsync(1);

        var first = Sampler.Watch();
        var second = Sampler.Watch();
        first.Dispose();
        first.Dispose();
        _services.Time.Advance(UsageSampler.WatchedInterval);
        (await SampleAsync(2)).At.ShouldBe(_start + UsageSampler.WatchedInterval);

        second.Dispose();
        await AdvanceStepwiseAsync(UsageSampler.Interval);
        (await SampleAsync(3)).At.ShouldBe(_start + UsageSampler.WatchedInterval + UsageSampler.Interval);
    }

    [Fact]
    public async Task Keeps_the_samples_of_the_last_ten_minutes()
    {
        Start();
        await SampleAsync(1);

        var last = _start;
        for (var i = 0; i < 70; i++)
        {
            _services.Time.Advance(UsageSampler.Interval);
            last += UsageSampler.Interval;
            await Eventually.TrueAsync(() => Sampler.Recent[^1].At == last);
        }

        Sampler.Recent.Count.ShouldBe(61);
        Sampler.Recent[0].At.ShouldBe(last - UsageSampler.Kept);
    }

    [Fact]
    public async Task Samples_the_host_and_each_running_server()
    {
        var minecraft = await AddServerAsync("minecraft", ContainerState.Running, MemorySize.FromGibibytes(6), cpu: 2);
        await AddServerAsync("valheim", ContainerState.Exited, MemorySize.FromGibibytes(4), cpu: 1);
        _services.Containers.Add(new SimulatedContainer("jellyfin", "jellyfin/jellyfin")
        {
            State = ContainerState.Running,
            Memory = MemorySize.FromGibibytes(1),
            Cpu = 0.5,
        });
        Start();

        var first = await SampleAsync(1);
        first.ServersRead.ShouldBeTrue();
        first.Servers.ShouldBe(new Dictionary<ServerId, ServerSample> { [minecraft] = new(MemorySize.FromGibibytes(6), null, null) });
        first.Host.ShouldNotBeNull().CpuPercent.ShouldBeNull();

        _services.Time.Advance(UsageSampler.Interval);
        var second = await SampleAsync(2);

        // Of the 8 cores, Minecraft keeps 2 busy and Jellyfin, which is no server, half of one.
        second.Servers[minecraft].CpuPercent.ShouldBe(25);
        second.Host.ShouldBe(new HostSample(
            SimulatedContainerRuntime.DefaultHostMemory,
            SimulatedHost.SystemMemory + MemorySize.FromGibibytes(7),
            MemorySize.Zero,
            CpuPercent: 31.25,
            CpuWaitPercent: 0,
            MemoryWaitPercent: 0,
            Load: 2.5));
    }

    [Fact]
    public async Task Without_Docker_the_host_is_still_sampled()
    {
        var minecraft = await AddServerAsync("minecraft", ContainerState.Running, MemorySize.FromGibibytes(6), cpu: 2);
        _services.Containers.BreakConnection();
        Start();

        var without = await SampleAsync(1);
        without.ServersRead.ShouldBeFalse();
        without.Servers.ShouldBeEmpty();
        without.Host.ShouldNotBeNull();

        _services.Containers.RestoreConnection();
        _services.Time.Advance(UsageSampler.Interval);

        var with = await SampleAsync(2);
        with.ServersRead.ShouldBeTrue();
        with.Servers.Keys.ShouldBe([minecraft]);
    }

    [Fact]
    public async Task A_server_that_stopped_and_started_again_starts_its_rates_afresh()
    {
        var minecraft = await AddServerAsync("minecraft", ContainerState.Running, MemorySize.FromGibibytes(6), cpu: 2);
        Start();
        await SampleAsync(1);

        (await _services.Containers.StopAsync("minecraft", Cancellation)).Succeeded.ShouldBeTrue();
        _services.Time.Advance(UsageSampler.Interval);
        (await SampleAsync(2)).Servers.ShouldBeEmpty();

        await _services.Containers.StartAsync("minecraft", Cancellation);
        _services.Time.Advance(UsageSampler.Interval);
        (await SampleAsync(3)).Servers[minecraft].CpuPercent.ShouldBeNull();

        _services.Time.Advance(UsageSampler.Interval);
        (await SampleAsync(4)).Servers[minecraft].CpuPercent.ShouldBe(25);
    }

    [Fact]
    public async Task A_failing_listener_stops_neither_the_sampling_nor_the_other_listeners()
    {
        var told = 0;
        Sampler.Sampled += (_, _) => throw new InvalidOperationException("A page broke.");
        Sampler.Sampled += (_, _) => Interlocked.Increment(ref told);
        Start();
        await SampleAsync(1);

        _services.Time.Advance(UsageSampler.Interval);
        await SampleAsync(2);

        Volatile.Read(ref told).ShouldBe(2);
    }

    private void Start() => _sampling = Sampler.RunAsync(_running.Token);

    /// <summary>
    /// Moves the clock on a second at a time, with a moment after each for the sampler, so
    /// a sample taken too early shows as taken too early.
    /// </summary>
    private async Task AdvanceStepwiseAsync(TimeSpan by)
    {
        for (var moved = TimeSpan.Zero; moved < by; moved += TimeSpan.FromSeconds(1))
        {
            _services.Time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(TimeSpan.FromMilliseconds(20), Cancellation);
        }
    }

    /// <summary>Waits until the sampler has taken this many samples, and returns the last.</summary>
    private async Task<UsageSample> SampleAsync(int count)
    {
        await Eventually.TrueAsync(() => Sampler.Recent.Count >= count);
        Sampler.Recent.Count.ShouldBe(count);
        return Sampler.Recent[^1];
    }

    private async Task<ServerId> AddServerAsync(string containerName, ContainerState state, MemorySize memory, double cpu)
    {
        _services.Containers.Add(new SimulatedContainer(containerName, "gamedeck/simulated-game:1")
        {
            State = state,
            Memory = memory,
            Cpu = cpu,
        });

        var owner = await OwnerAsync();
        await using var scope = _services.CreateScope();
        var adopted = await scope.ServiceProvider.GetRequiredService<ServerManagement>()
            .AdoptAsync(owner, containerName, containerName, Cancellation);
        return adopted.Value.Id;
    }

    private async Task<Actor> OwnerAsync() => _owner ??= await _services.CreateOwnerAsync();
}

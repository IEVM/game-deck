using GameDeck.Core;
using GameDeck.Core.Containers;
using GameDeck.Simulation.Containers;
using Microsoft.Extensions.Time.Testing;

namespace GameDeck.Simulation.Tests.Containers;

/// <summary>Timing that only the simulation can show exactly, on a clock the test moves.</summary>
public sealed class SimulatedContainerRuntimeTests
{
    private static readonly TimeSpan _saving = TimeSpan.FromSeconds(30);

    // Continuations run on the thread pool, so a finished stop needs a moment to be seen.
    private static readonly TimeSpan _moment = TimeSpan.FromSeconds(5);

    private readonly FakeTimeProvider _time = new();
    private readonly SimulatedContainerRuntime _runtime;

    public SimulatedContainerRuntimeTests()
    {
        _runtime = new SimulatedContainerRuntime(_time);
        _runtime.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server")
        {
            State = ContainerState.Running,
            StopDuration = _saving,
        });
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stopping_takes_as_long_as_the_game_needs_to_save()
    {
        var stopping = _runtime.StopAsync("enshrouded", Cancellation);

        _time.Advance(_saving - TimeSpan.FromSeconds(1));
        stopping.IsCompleted.ShouldBeFalse();
        (await StateAsync()).ShouldBe(ContainerState.Running);

        _time.Advance(TimeSpan.FromSeconds(1));
        (await stopping.WaitAsync(_moment, Cancellation)).Succeeded.ShouldBeTrue();
        (await StateAsync()).ShouldBe(ContainerState.Exited);
    }

    [Fact]
    public async Task Says_a_container_is_stopping_from_when_its_stop_begins_until_it_has_stopped()
    {
        _runtime.IsStopping("enshrouded").ShouldBeFalse();

        var stopping = _runtime.StopAsync("enshrouded", Cancellation);
        _runtime.IsStopping("enshrouded").ShouldBeTrue();

        _time.Advance(_saving);
        await stopping.WaitAsync(_moment, Cancellation);
        _runtime.IsStopping("enshrouded").ShouldBeFalse();
        _runtime.IsStopping("valheim").ShouldBeFalse();
    }

    [Fact]
    public async Task A_second_stop_waits_for_the_first_and_the_container_stops_once()
    {
        using var watching = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        watching.CancelAfter(_moment);
        await using var changes = _runtime.Watch(watching.Token).GetAsyncEnumerator(watching.Token);

        var first = _runtime.StopAsync("enshrouded", Cancellation);
        var second = _runtime.StopAsync("enshrouded", Cancellation);
        _time.Advance(_saving);
        await Task.WhenAll(first, second).WaitAsync(_moment, Cancellation);

        // Starting again marks the end: everything before it has been reported by then.
        await _runtime.StartAsync("enshrouded", Cancellation);
        (await NextStateAsync(changes)).ShouldBe(ContainerState.Exited);
        (await NextStateAsync(changes)).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task Removing_a_container_that_is_stopping_ends_the_wait()
    {
        var stopping = _runtime.StopAsync("enshrouded", Cancellation);

        _runtime.Remove("enshrouded");

        (await stopping.WaitAsync(_moment, Cancellation)).Succeeded.ShouldBeTrue();
        (await _runtime.ListAsync(Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_lost_connection_fails_watching_and_requests_until_it_is_restored()
    {
        await using var changes = _runtime.Watch(Cancellation).GetAsyncEnumerator(Cancellation);

        _runtime.BreakConnection();

        await Should.ThrowAsync<IOException>(async () => await changes.MoveNextAsync());
        await Should.ThrowAsync<IOException>(() => _runtime.ListAsync(Cancellation));
        await Should.ThrowAsync<IOException>(() => _runtime.StopAsync("enshrouded", Cancellation));
        await Should.ThrowAsync<IOException>(() => _runtime.GetHostMemoryAsync(Cancellation));
        await using var later = _runtime.Watch(Cancellation).GetAsyncEnumerator(Cancellation);
        await Should.ThrowAsync<IOException>(async () => await later.MoveNextAsync());

        _runtime.RestoreConnection();

        // The container carried on running meanwhile.
        (await StateAsync()).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task A_running_game_uses_as_much_CPU_as_it_wants()
    {
        _runtime.SetUsage("enshrouded", MemorySize.FromGibibytes(6), cpu: 1.5);

        _time.Advance(TimeSpan.FromSeconds(10));
        var usage = await UsageAsync();

        usage.ReadAt.ShouldBe(_time.GetUtcNow());
        usage.Memory.ShouldBe(MemorySize.FromGibibytes(6));
        usage.CpuTime.ShouldBe(TimeSpan.FromSeconds(15));
        usage.CpuPeriods.ShouldBe(0);
        usage.ThrottledPeriods.ShouldBe(0);
    }

    [Fact]
    public async Task A_change_in_usage_counts_from_when_it_happens()
    {
        _runtime.SetUsage("enshrouded", MemorySize.FromGibibytes(6), cpu: 1);
        _time.Advance(TimeSpan.FromSeconds(10));
        _runtime.SetUsage("enshrouded", MemorySize.FromGibibytes(6), cpu: 3);
        _time.Advance(TimeSpan.FromSeconds(10));

        (await UsageAsync()).CpuTime.ShouldBe(TimeSpan.FromSeconds(40));
    }

    [Fact]
    public async Task A_CPU_limit_holds_a_game_back_and_counts_the_periods_it_was_throttled_in()
    {
        _runtime.Add(new SimulatedContainer("valheim", "lloesche/valheim-server")
        {
            State = ContainerState.Running,
            Cpu = 2,
            CpuLimit = 1,
        });
        _time.Advance(TimeSpan.FromSeconds(10));
        _runtime.SetUsage("valheim", MemorySize.FromGibibytes(3), cpu: 0.5);
        _time.Advance(TimeSpan.FromSeconds(10));

        var usage = (await _runtime.ReadUsageAsync(["valheim"], Cancellation))["valheim"];

        // 10 seconds held to the 1 core it may use, then 10 seconds at the half it wants.
        usage.CpuTime.ShouldBe(TimeSpan.FromSeconds(15));
        usage.CpuPeriods.ShouldBe(200);
        usage.ThrottledPeriods.ShouldBe(100);
    }

    [Fact]
    public async Task A_stopped_game_uses_nothing_and_counts_again_from_its_next_start()
    {
        _runtime.SetUsage("enshrouded", MemorySize.FromGibibytes(6), cpu: 1);
        _time.Advance(TimeSpan.FromSeconds(10));
        var stopping = _runtime.StopAsync("enshrouded", Cancellation);
        _time.Advance(_saving);
        await stopping.WaitAsync(_moment, Cancellation);

        _time.Advance(TimeSpan.FromHours(1));
        (await _runtime.ReadUsageAsync(["enshrouded"], Cancellation)).ShouldBeEmpty();

        await _runtime.StartAsync("enshrouded", Cancellation);
        _time.Advance(TimeSpan.FromSeconds(5));
        (await UsageAsync()).CpuTime.ShouldBe(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_game_writes_its_start_log_each_time_it_starts()
    {
        _runtime.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server")
        {
            StartLog = ["Preparing level \"world\"", "Done (4.215s)! For help, type \"help\""],
        });
        await _runtime.StartAsync("minecraft", Cancellation);
        await _runtime.StopAsync("minecraft", Cancellation);
        _time.Advance(TimeSpan.FromMinutes(1));
        var since = _time.GetUtcNow();

        await _runtime.StartAsync("minecraft", Cancellation);
        var logs = await _runtime.FollowLogsSinceAsync("minecraft", since, Cancellation);
        await _runtime.StopAsync("minecraft", Cancellation);

        (await logs.Value.ToListAsync(Cancellation)).ShouldBe(["Preparing level \"world\"", "Done (4.215s)! For help, type \"help\""]);
        (await (await _runtime.FollowLogsAsync("minecraft", tail: 10, Cancellation)).Value.CountAsync(Cancellation)).ShouldBe(4);
    }

    [Fact]
    public async Task The_host_has_as_much_RAM_as_the_test_gives_it()
    {
        (await _runtime.GetHostMemoryAsync(Cancellation)).ShouldBe(SimulatedContainerRuntime.DefaultHostMemory);

        _runtime.HostMemory = MemorySize.FromGibibytes(16);

        (await _runtime.GetHostMemoryAsync(Cancellation)).ShouldBe(MemorySize.FromGibibytes(16));
        Should.Throw<ArgumentOutOfRangeException>(() => _runtime.HostMemory = MemorySize.Zero);
    }

    private async Task<ContainerUsage> UsageAsync() =>
        (await _runtime.ReadUsageAsync(["enshrouded"], Cancellation))["enshrouded"];

    private static async Task<ContainerState?> NextStateAsync(IAsyncEnumerator<ContainerChange> changes)
    {
        (await changes.MoveNextAsync()).ShouldBeTrue();
        return changes.Current.Container?.State;
    }

    private async Task<ContainerState> StateAsync() =>
        (await _runtime.ListAsync(Cancellation)).Single().State;
}

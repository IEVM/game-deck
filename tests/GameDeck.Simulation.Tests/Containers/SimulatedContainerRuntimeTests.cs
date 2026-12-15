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
    public async Task The_host_has_as_much_RAM_as_the_test_gives_it()
    {
        (await _runtime.GetHostMemoryAsync(Cancellation)).ShouldBe(SimulatedContainerRuntime.DefaultHostMemory);

        _runtime.HostMemory = MemorySize.FromGibibytes(16);

        (await _runtime.GetHostMemoryAsync(Cancellation)).ShouldBe(MemorySize.FromGibibytes(16));
        Should.Throw<ArgumentOutOfRangeException>(() => _runtime.HostMemory = MemorySize.Zero);
    }

    private static async Task<ContainerState?> NextStateAsync(IAsyncEnumerator<ContainerChange> changes)
    {
        (await changes.MoveNextAsync()).ShouldBeTrue();
        return changes.Current.Container?.State;
    }

    private async Task<ContainerState> StateAsync() =>
        (await _runtime.ListAsync(Cancellation)).Single().State;
}

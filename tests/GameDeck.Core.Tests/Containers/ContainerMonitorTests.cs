using GameDeck.Core.Containers;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Containers;

public sealed class ContainerMonitorTests : IAsyncLifetime
{
    // The monitor follows changes in the background; a moment is plenty for it to catch up.
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(5);

    private readonly CancellationTokenSource _running = new();
    private TestServices _services = null!;
    private ContainerMonitor _monitor = null!;
    private Task _monitoring = Task.CompletedTask;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _services.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        _services.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));

        _monitor = _services.Provider.GetRequiredService<ContainerMonitor>();
        _monitoring = _monitor.RunAsync(_running.Token);
        await EventuallyAsync(() => _monitor.IsAvailable);
    }

    public async ValueTask DisposeAsync()
    {
        await _running.CancelAsync();
        await _monitoring;
        _running.Dispose();
        await _services.DisposeAsync();
    }

    [Fact]
    public void Knows_every_container_on_the_host()
    {
        _monitor.Containers.Keys.ShouldBe(["minecraft", "valheim"], ignoreOrder: true);
        _monitor.Containers["minecraft"].State.ShouldBe(ContainerState.Running);
        _monitor.Containers["valheim"].State.ShouldBe(ContainerState.Exited);
    }

    [Fact]
    public async Task Follows_changes_and_tells_whoever_listens()
    {
        var told = 0;
        _monitor.Changed += (_, _) => Interlocked.Increment(ref told);

        await _services.Containers.StartAsync("valheim", Cancellation);
        _services.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server"));
        _services.Containers.Remove("minecraft");

        await EventuallyAsync(() => !_monitor.Containers.ContainsKey("minecraft"));
        _monitor.Containers["valheim"].State.ShouldBe(ContainerState.Running);
        _monitor.Containers["enshrouded"].State.ShouldBe(ContainerState.Exited);
        Volatile.Read(ref told).ShouldBe(3);
    }

    [Fact]
    public async Task Knows_nothing_while_the_connection_is_lost_and_catches_up_after_reconnecting()
    {
        _services.Containers.BreakConnection();
        await EventuallyAsync(() => !_monitor.IsAvailable);
        _monitor.Containers.ShouldBeEmpty();

        // What changes meanwhile is not reported; listing again after reconnecting finds it.
        _services.Containers.Remove("minecraft");
        _services.Containers.RestoreConnection();

        await ReconnectAsync();
        _monitor.Containers.Keys.ShouldBe(["valheim"]);
    }

    [Fact]
    public async Task Keeps_trying_until_the_connection_is_back()
    {
        _services.Containers.BreakConnection();
        await EventuallyAsync(() => !_monitor.IsAvailable);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            _services.Time.Advance(ContainerMonitor.ReconnectDelay);
            await Task.Delay(TimeSpan.FromMilliseconds(50), Cancellation);
        }

        _monitor.IsAvailable.ShouldBeFalse();

        _services.Containers.RestoreConnection();
        await ReconnectAsync();
    }

    [Fact]
    public async Task A_listener_that_fails_does_not_stop_the_monitoring()
    {
        _monitor.Changed += (_, _) => throw new InvalidOperationException("A page that fails to update.");

        await _services.Containers.StartAsync("valheim", Cancellation);
        await _services.Containers.StopAsync("minecraft", Cancellation);

        await EventuallyAsync(() => _monitor.Containers["minecraft"].State == ContainerState.Exited);
        _monitor.Containers["valheim"].State.ShouldBe(ContainerState.Running);
        _monitor.IsAvailable.ShouldBeTrue();
    }

    [Fact]
    public async Task Stops_when_the_panel_stops()
    {
        await _running.CancelAsync();

        await _monitoring.WaitAsync(_patience, Cancellation);
    }

    /// <summary>
    /// Moves the clock on until the monitor has reconnected. It may not be waiting yet when
    /// the clock first moves, so this keeps moving it; moving it too often does no harm.
    /// </summary>
    private Task ReconnectAsync() => EventuallyAsync(() =>
    {
        _services.Time.Advance(ContainerMonitor.ReconnectDelay);
        return _monitor.IsAvailable;
    });

    private static async Task EventuallyAsync(Func<bool> condition)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        patience.CancelAfter(_patience);
        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), patience.Token);
        }
    }
}

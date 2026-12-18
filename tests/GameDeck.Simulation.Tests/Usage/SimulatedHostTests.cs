using GameDeck.Core;
using GameDeck.Core.Containers;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.Usage;
using Microsoft.Extensions.Time.Testing;

namespace GameDeck.Simulation.Tests.Usage;

public sealed class SimulatedHostTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly SimulatedContainerRuntime _runtime;
    private readonly SimulatedHost _host;

    public SimulatedHostTests()
    {
        _runtime = new SimulatedContainerRuntime(_time) { HostMemory = MemorySize.FromGibibytes(16) };
        _host = new SimulatedHost(_runtime, _time);
        _runtime.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server")
        {
            State = ContainerState.Running,
            Memory = MemorySize.FromGibibytes(6),
            Cpu = 1.5,
        });
        _runtime.Add(new SimulatedContainer("valheim", "lloesche/valheim-server")
        {
            State = ContainerState.Exited,
            Memory = MemorySize.FromGibibytes(4),
            Cpu = 1,
        });
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Uses_what_the_system_and_the_running_containers_use()
    {
        _time.Advance(TimeSpan.FromSeconds(10));

        var usage = await _host.ReadAsync(Cancellation);

        usage.ReadAt.ShouldBe(_time.GetUtcNow());
        usage.Memory.ShouldBe(MemorySize.FromGibibytes(16));
        usage.MemoryUsed.ShouldBe(SimulatedHost.SystemMemory + MemorySize.FromGibibytes(6));
        usage.SwapUsed.ShouldBe(MemorySize.Zero);
        usage.Cores.ShouldBe(SimulatedHost.DefaultCores);
        usage.CpuTime.ShouldBe(TimeSpan.FromSeconds(80));
        usage.CpuBusy.ShouldBe(TimeSpan.FromSeconds(15));
        usage.CpuWait.ShouldBe(TimeSpan.Zero);
        usage.MemoryWait.ShouldBe(TimeSpan.Zero);
        usage.Load.ShouldBe(1.5);
    }

    [Fact]
    public async Task Counts_at_the_rate_seen_when_it_is_read()
    {
        await _host.ReadAsync(Cancellation);
        _time.Advance(TimeSpan.FromSeconds(10));
        await _runtime.StartAsync("valheim", Cancellation);

        var usage = await _host.ReadAsync(Cancellation);

        usage.MemoryUsed.ShouldBe(SimulatedHost.SystemMemory + MemorySize.FromGibibytes(10));
        usage.CpuBusy.ShouldBe(TimeSpan.FromSeconds(25));
    }

    [Fact]
    public async Task What_does_not_fit_waits()
    {
        _host.Cores = 2;
        _runtime.HostMemory = MemorySize.FromGibibytes(8);
        await _runtime.StartAsync("valheim", Cancellation);
        _time.Advance(TimeSpan.FromSeconds(10));

        var usage = await _host.ReadAsync(Cancellation);

        usage.MemoryUsed.ShouldBe(MemorySize.FromGibibytes(8));
        usage.SwapUsed.ShouldBe(SimulatedHost.SystemMemory + MemorySize.FromGibibytes(2));
        usage.MemoryWait.ShouldBe(TimeSpan.FromSeconds(10));
        usage.CpuTime.ShouldBe(TimeSpan.FromSeconds(20));
        usage.CpuBusy.ShouldBe(TimeSpan.FromSeconds(20));
        usage.CpuWait.ShouldBe(TimeSpan.FromSeconds(10));
        usage.Load.ShouldBe(2.5);
    }

    [Fact]
    public async Task A_container_held_to_a_CPU_limit_counts_with_what_it_may_use()
    {
        _runtime.Add(new SimulatedContainer("palworld", "thijsvanloef/palworld-server-docker")
        {
            State = ContainerState.Running,
            Cpu = 4,
            CpuLimit = 2,
        });
        _time.Advance(TimeSpan.FromSeconds(10));

        var usage = await _host.ReadAsync(Cancellation);

        // Enshrouded's 1.5 cores and the 2 Palworld may use.
        usage.CpuBusy.ShouldBe(TimeSpan.FromSeconds(35));
        usage.Load.ShouldBe(3.5);
    }

    [Fact]
    public void A_host_has_at_least_one_core() =>
        Should.Throw<ArgumentOutOfRangeException>(() => _host.Cores = 0);
}

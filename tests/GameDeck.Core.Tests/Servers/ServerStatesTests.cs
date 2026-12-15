using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;

namespace GameDeck.Core.Tests.Servers;

public sealed class ServerStatesTests : IAsyncLifetime
{
    private TestServices _services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _services = await TestServices.StartAsync();

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Theory]
    [InlineData(ContainerState.Running, ServerState.Running)]
    [InlineData(ContainerState.Restarting, ServerState.Restarting)]
    [InlineData(ContainerState.Paused, ServerState.Paused)]
    [InlineData(ContainerState.Created, ServerState.Stopped)]
    [InlineData(ContainerState.Exited, ServerState.Stopped)]
    [InlineData(ContainerState.Dead, ServerState.Stopped)]
    [InlineData(ContainerState.Removing, ServerState.Missing)]
    public async Task A_server_is_in_the_state_its_container_is_in(ContainerState container, ServerState server)
    {
        _services.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = container });

        var monitor = await _services.StartContainerMonitorAsync();

        monitor.StateOf(Server("minecraft")).ShouldBe(server);
    }

    [Fact]
    public async Task Every_container_state_means_something_for_a_server()
    {
        foreach (var state in Enum.GetValues<ContainerState>())
        {
            _services.Containers.Add(new SimulatedContainer($"container-{state}", "itzg/minecraft-server") { State = state });
        }

        var monitor = await _services.StartContainerMonitorAsync();

        foreach (var state in Enum.GetValues<ContainerState>())
        {
            Should.NotThrow(() => monitor.StateOf(Server($"container-{state}")));
        }
    }

    [Fact]
    public async Task A_server_whose_container_is_gone_is_missing()
    {
        var monitor = await _services.StartContainerMonitorAsync();

        monitor.StateOf(Server("minecraft")).ShouldBe(ServerState.Missing);
    }

    [Fact]
    public async Task Nothing_is_known_while_Docker_cannot_be_reached()
    {
        _services.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        var monitor = await _services.StartContainerMonitorAsync();

        _services.Containers.BreakConnection();
        await Eventually.TrueAsync(() => !monitor.IsAvailable);

        monitor.StateOf(Server("minecraft")).ShouldBe(ServerState.Unknown);
        monitor.StateOf(Server("valheim")).ShouldBe(ServerState.Unknown);
    }

    [Fact]
    public async Task The_state_follows_the_container()
    {
        _services.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        var monitor = await _services.StartContainerMonitorAsync();
        var server = Server("minecraft");

        await _services.Containers.StartAsync("minecraft", Cancellation);

        await Eventually.TrueAsync(() => monitor.StateOf(server) == ServerState.Running);
    }

    private ServerSummary Server(string containerName) =>
        new(ServerId.New(), "Minecraft", containerName, _services.Time.GetUtcNow());
}

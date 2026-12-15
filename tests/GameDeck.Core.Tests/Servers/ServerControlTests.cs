using GameDeck.Core.Activity;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Servers;

public sealed class ServerControlTests : IAsyncLifetime
{
    private static readonly TimeSpan _saving = TimeSpan.FromSeconds(30);

    private TestServices _services = null!;
    private Actor _owner = null!;
    private ServerOperations _operations = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _owner = await _services.CreateOwnerAsync();
        _operations = _services.Provider.GetRequiredService<ServerOperations>();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task The_owner_starts_a_server_and_it_is_logged()
    {
        var server = await AdoptAsync("minecraft", ContainerState.Exited);

        var started = await WithAsync(control => control.StartAsync(_owner, server.Id, Cancellation));

        started.Succeeded.ShouldBeTrue();
        await FinishedAsync(server);
        (await StateOfAsync("minecraft")).ShouldBe(ContainerState.Running);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.ServerStarted);
        logged.ActorName.ShouldBe(TestAccounts.OwnerName);
        logged.SubjectName.ShouldBe("Minecraft");
        logged.Details.ShouldBeNull();
    }

    [Fact]
    public async Task A_stop_goes_on_in_the_background_until_the_game_has_saved()
    {
        var server = await AdoptAsync("minecraft", ContainerState.Running, _saving);

        var stopped = await WithAsync(control => control.StopAsync(_owner, server.Id, Cancellation));

        // The request has ended, its scope with it; the stop has only begun.
        stopped.Succeeded.ShouldBeTrue();
        _operations.Find(server.Id).ShouldBe(new ServerOperationStatus(ServerOperation.Stop, TestAccounts.OwnerName, _services.Time.GetUtcNow()));
        (await StateOfAsync("minecraft")).ShouldBe(ContainerState.Running);

        await SavedAndFinishedAsync(server);
        (await StateOfAsync("minecraft")).ShouldBe(ContainerState.Exited);
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.ServerStopped);
    }

    [Fact]
    public async Task The_owner_restarts_a_server()
    {
        var server = await AdoptAsync("minecraft", ContainerState.Running);

        var restarted = await WithAsync(control => control.RestartAsync(_owner, server.Id, Cancellation));

        restarted.Succeeded.ShouldBeTrue();
        await FinishedAsync(server);
        (await StateOfAsync("minecraft")).ShouldBe(ContainerState.Running);
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.ServerRestarted);
    }

    [Fact]
    public async Task One_operation_at_a_time_per_server()
    {
        var minecraft = await AdoptAsync("minecraft", ContainerState.Running, _saving);
        var valheim = await AdoptAsync("valheim", ContainerState.Running, _saving);
        await WithAsync(control => control.StopAsync(_owner, minecraft.Id, Cancellation));

        var startedMeanwhile = await WithAsync(control => control.StartAsync(_owner, minecraft.Id, Cancellation));
        var otherServer = await WithAsync(control => control.StopAsync(_owner, valheim.Id, Cancellation));

        startedMeanwhile.Error.ShouldBe(ServerErrors.Busy("Minecraft", ServerOperation.Stop));
        startedMeanwhile.Error!.Message.ShouldBe("Minecraft is still stopping. Try again once it has finished.");
        otherServer.Succeeded.ShouldBeTrue();

        await SavedAndFinishedAsync(minecraft);

        var startedAfterwards = await WithAsync(control => control.StartAsync(_owner, minecraft.Id, Cancellation));
        startedAfterwards.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_failure_is_kept_and_logged_until_the_next_operation()
    {
        var server = await AdoptAsync("minecraft", state: null);

        await WithAsync(control => control.StartAsync(_owner, server.Id, Cancellation));

        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        var failure = ContainerErrors.NotFound("minecraft");
        _operations.Find(server.Id)!.Failure.ShouldBe(failure);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.ServerStartFailed);
        logged.Details.ShouldBe(failure.Message);

        _services.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        (await WithAsync(control => control.StartAsync(_owner, server.Id, Cancellation))).Succeeded.ShouldBeTrue();
        await FinishedAsync(server);
    }

    [Fact]
    public async Task Losing_Docker_midway_fails_the_operation()
    {
        var server = await AdoptAsync("minecraft", ContainerState.Running);
        _services.Containers.BreakConnection();

        await WithAsync(control => control.StopAsync(_owner, server.Id, Cancellation));

        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        _operations.Find(server.Id)!.Failure.ShouldBe(ServerErrors.OperationFailed(ServerOperation.Stop));
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.ServerStopFailed);
    }

    [Fact]
    public async Task Pages_hear_when_an_operation_begins_and_ends()
    {
        var server = await AdoptAsync("minecraft", ContainerState.Running, _saving);
        var told = 0;
        _operations.Changed += (_, _) => Interlocked.Increment(ref told);

        await WithAsync(control => control.StopAsync(_owner, server.Id, Cancellation));
        Volatile.Read(ref told).ShouldBe(1);

        await SavedAndFinishedAsync(server);
        Volatile.Read(ref told).ShouldBe(2);
    }

    [Fact]
    public async Task Only_the_owner_controls_servers_for_now()
    {
        var server = await AdoptAsync("minecraft", ContainerState.Exited);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        foreach (var actor in new[] { friend, Actor.Anonymous })
        {
            (await WithAsync(control => control.StartAsync(actor, server.Id, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
            (await WithAsync(control => control.StopAsync(actor, server.Id, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
            (await WithAsync(control => control.RestartAsync(actor, server.Id, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        }

        _operations.Find(server.Id).ShouldBeNull();
        (await StateOfAsync("minecraft")).ShouldBe(ContainerState.Exited);
    }

    [Fact]
    public async Task A_server_no_longer_in_the_panel_is_not_found()
    {
        var started = await WithAsync(control => control.StartAsync(_owner, ServerId.New(), Cancellation));

        started.Error.ShouldBe(ServerErrors.NotFound);
    }

    /// <summary>Adopts a server, with a container in the given state, or none if null.</summary>
    private async Task<ServerSummary> AdoptAsync(string containerName, ContainerState? state, TimeSpan stopDuration = default)
    {
        if (state is { } existing)
        {
            _services.Containers.Add(new SimulatedContainer(containerName, "itzg/minecraft-server") { State = existing, StopDuration = stopDuration });
        }

        await using var scope = _services.CreateScope();
        var name = char.ToUpperInvariant(containerName[0]) + containerName[1..];
        return (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, name, containerName, Cancellation)).Value;
    }

    private async Task<Result> WithAsync(Func<ServerControl, Task<Result>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ServerControl>());
    }

    private Task FinishedAsync(ServerSummary server) => Eventually.TrueAsync(() => _operations.Find(server.Id) is null);

    /// <summary>
    /// Moves the clock on until the stop has finished. The stop may not be waiting for the
    /// game to save yet when the clock first moves, so this keeps moving it.
    /// </summary>
    private Task SavedAndFinishedAsync(ServerSummary server) => Eventually.TrueAsync(() =>
    {
        _services.Time.Advance(_saving);
        return _operations.Find(server.Id) is null;
    });

    private async Task<ContainerState> StateOfAsync(string containerName) =>
        (await _services.Containers.ListAsync(Cancellation)).Single(container => container.Name == containerName).State;

    private async Task<ActivityEntry> LatestActivityAsync()
    {
        var log = _services.Provider.GetRequiredService<IActivityLog>();
        return (await log.ListRecentAsync(1, Cancellation)).Single();
    }
}

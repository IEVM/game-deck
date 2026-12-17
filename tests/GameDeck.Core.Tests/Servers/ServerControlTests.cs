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

        // Pages hear once the operation has ended, just after it no longer shows.
        await SavedAndFinishedAsync(server);
        await Eventually.TrueAsync(() => Volatile.Read(ref told) == 2);
    }

    [Fact]
    public async Task A_friend_starts_with_the_Start_permission_and_stops_with_Stop_Restart()
    {
        var server = await AdoptAsync("minecraft", ContainerState.Exited);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        (await WithAsync(control => control.StartAsync(friend, server.Id, Cancellation))).Succeeded.ShouldBeTrue();
        await FinishedAsync(server);
        (await LatestActivityAsync()).ActorName.ShouldBe("anna");

        var refused = ServerErrors.NotAllowed("Minecraft", ServerPermissions.StopRestart);
        (await WithAsync(control => control.StopAsync(friend, server.Id, Cancellation))).Error.ShouldBe(refused);
        (await WithAsync(control => control.RestartAsync(friend, server.Id, Cancellation))).Error.ShouldBe(refused);
        refused.Message.ShouldBe("You may not stop or restart Minecraft. The owner can allow it.");
        _operations.Find(server.Id).ShouldBeNull();

        await GrantAsync(friend, server, ServerPermissions.StopRestart);
        (await WithAsync(control => control.StopAsync(friend, server.Id, Cancellation))).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_friend_without_the_Start_permission_cannot_start()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        var server = await AdoptAsync("minecraft", ContainerState.Exited);

        var started = await WithAsync(control => control.StartAsync(friend, server.Id, Cancellation));

        started.Error.ShouldBe(ServerErrors.NotAllowed("Minecraft", ServerPermissions.Start));
        (await StateOfAsync("minecraft")).ShouldBe(ContainerState.Exited);
    }

    [Fact]
    public async Task Nobody_signed_out_controls_servers()
    {
        var server = await AdoptAsync("minecraft", ContainerState.Exited);

        (await WithAsync(control => control.StartAsync(Actor.Anonymous, server.Id, Cancellation))).Error.ShouldBe(ServerErrors.NotSignedIn);
        (await WithAsync(control => control.StopAsync(Actor.Anonymous, server.Id, Cancellation))).Error.ShouldBe(ServerErrors.NotSignedIn);
        _operations.Find(server.Id).ShouldBeNull();
    }

    [Fact]
    public async Task A_server_on_one_of_GameDecks_own_containers_is_not_controlled()
    {
        // Adopted before its container existed, so nothing could tell it was GameDeck's.
        var server = await AdoptAsync("gamedeck-docker-proxy-1", state: null);
        var monitor = await _services.StartContainerMonitorAsync();
        _services.Containers.Add(new SimulatedContainer("gamedeck-docker-proxy-1", "wollomatic/socket-proxy") { State = ContainerState.Running, IsPartOfGameDeck = true });
        await Eventually.TrueAsync(() => monitor.Containers.ContainsKey("gamedeck-docker-proxy-1"));
        var refused = ServerErrors.PartOfGameDeck("gamedeck-docker-proxy-1");

        (await WithAsync(control => control.StopAsync(_owner, server.Id, Cancellation))).Error.ShouldBe(refused);
        (await WithAsync(control => control.RestartAsync(_owner, server.Id, Cancellation))).Error.ShouldBe(refused);
        (await WithAsync(control => control.StartBeyondCapacityAsync(_owner, server.Id, Cancellation))).Error.ShouldBe(refused);

        _operations.Find(server.Id).ShouldBeNull();
        (await StateOfAsync("gamedeck-docker-proxy-1")).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task Stopping_the_panel_lets_a_running_stop_finish_and_begins_nothing_new()
    {
        var minecraft = await _services.BeginSlowStopAsync(_owner, "minecraft", _saving);
        var valheim = await AdoptAsync("valheim", ContainerState.Exited);

        var stopping = _services.StopHostedServicesAsync(Cancellation);

        var startedMeanwhile = await WithAsync(control => control.StartAsync(_owner, valheim.Id, Cancellation));
        startedMeanwhile.Error.ShouldBe(ServerErrors.PanelStopping);
        stopping.IsCompleted.ShouldBeFalse();

        await SavedAndFinishedAsync(minecraft);
        await stopping;
        (await StateOfAsync("minecraft")).ShouldBe(ContainerState.Exited);
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.ServerStopped);
        (await StateOfAsync("valheim")).ShouldBe(ContainerState.Exited);
    }

    [Fact]
    public async Task Stopping_the_panel_gives_up_on_a_running_stop_when_the_host_does()
    {
        await _services.BeginSlowStopAsync(_owner, "minecraft", _saving);
        using var host = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var stopping = _services.StopHostedServicesAsync(host.Token);
        await host.CancelAsync();

        await stopping;
        (await StateOfAsync("minecraft")).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public void Stopping_the_panel_without_running_operations_takes_no_time() =>
        _services.StopHostedServicesAsync(Cancellation).IsCompletedSuccessfully.ShouldBeTrue();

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

    private async Task GrantAsync(Actor friend, ServerSummary server, ServerPermissions permissions)
    {
        await using var scope = _services.CreateScope();
        var access = scope.ServiceProvider.GetRequiredService<ServerAccess>();
        var granted = (await access.ListForFriendAsync(_owner, friend.UserId!.Value, Cancellation)).Value.GetValueOrDefault(server.Id);
        (await access.SetAsync(_owner, friend.UserId!.Value, server.Id, granted | permissions, Cancellation)).Succeeded.ShouldBeTrue();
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

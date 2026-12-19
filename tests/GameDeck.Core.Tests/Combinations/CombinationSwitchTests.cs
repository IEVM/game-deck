using GameDeck.Core.Activity;
using GameDeck.Core.Capacity;
using GameDeck.Core.Combinations;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Core.Tests.Capacity;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Combinations;

/// <summary>
/// Switching to quick combinations, on a host with 16 GiB, of which the default limits
/// keep 6 GiB back, so 10 GiB are left for servers.
/// </summary>
public sealed class CombinationSwitchTests : IAsyncLifetime
{
    private TestServices _services = null!;
    private GatedContainerRuntime _runtime = null!;
    private Actor _owner = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private CombinationSwitcher Switcher => _services.Provider.GetRequiredService<CombinationSwitcher>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync(services =>
        {
            services.AddSingleton<GatedContainerRuntime>();
            services.AddSingleton<IContainerRuntime>(provider => provider.GetRequiredService<GatedContainerRuntime>());
        });
        _services.Containers.HostMemory = MemorySize.FromGibibytes(16);
        _runtime = _services.Provider.GetRequiredService<GatedContainerRuntime>();
        _owner = await _services.CreateOwnerAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _runtime.Stopping.Open();
        await _services.DisposeAsync();
    }

    [Fact]
    public async Task Stops_every_other_server_first_then_starts_its_own()
    {
        var minecraft = await AdoptAsync("Minecraft", ContainerState.Running);
        var valheim = await AdoptAsync("Valheim", ContainerState.Running);
        var enshrouded = await AdoptAsync("Enshrouded", ContainerState.Exited);
        await AdoptAsync("Terraria", ContainerState.Exited);
        _services.Containers.Add(new SimulatedContainer("jellyfin", "jellyfin/jellyfin") { State = ContainerState.Running });
        await _services.StartContainerMonitorAsync();
        var weekend = await CombineAsync("Weekend", valheim, enshrouded);

        var preview = (await WithAsync(combinations => combinations.PreviewAsync(_owner, weekend, Cancellation))).Value;
        preview.ToStop.Select(server => server.Name).ShouldBe(["Minecraft"]);
        preview.ToStart.Select(server => server.Name).ShouldBe(["Enshrouded"]);
        preview.Needed.ShouldBe(MemorySize.FromGibibytes(8));
        preview.Available.ShouldBe(MemorySize.FromGibibytes(10));
        preview.Fits.ShouldBeTrue();

        _runtime.Stopping.Close();
        (await WithAsync(combinations => combinations.SwitchAsync(_owner, weekend, Cancellation))).Succeeded.ShouldBeTrue();

        // Enshrouded waits until Minecraft has stopped.
        await Eventually.TrueAsync(() => _runtime.Stopping.Waiting == 1);
        Switcher.Current.ShouldNotBeNull().Name.ShouldBe("Weekend");
        Operations.Find(enshrouded.Id).ShouldBeNull();

        _runtime.Stopping.Open();
        await Eventually.TrueAsync(() => Switcher.Current is null && Operations.Find(enshrouded.Id) is null);

        (await StatesAsync()).ShouldBe(new Dictionary<string, ContainerState>
        {
            ["minecraft"] = ContainerState.Exited,
            ["valheim"] = ContainerState.Running,
            ["enshrouded"] = ContainerState.Running,
            ["terraria"] = ContainerState.Exited,
            ["jellyfin"] = ContainerState.Running,
        }, ignoreOrder: true);
        (await ActivityAsync()).ShouldBe(
        [
            (ActivityAction.ServerStarted, "Enshrouded", null),
            (ActivityAction.ServerStopped, "Minecraft", null),
            (ActivityAction.CombinationSwitched, "Weekend", "stopping Minecraft; starting Enshrouded"),
        ]);
    }

    [Fact]
    public async Task Nothing_starts_if_a_server_does_not_stop()
    {
        await AdoptAsync("Minecraft", ContainerState.Running);
        var enshrouded = await AdoptAsync("Enshrouded", ContainerState.Exited);
        await _services.StartContainerMonitorAsync();
        var weekend = await CombineAsync("Weekend", enshrouded);
        _runtime.StopFailure = new Error("test.stuck", "Docker gave up.");

        (await WithAsync(combinations => combinations.SwitchAsync(_owner, weekend, Cancellation))).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => Switcher.Current is null);
        (await StatesAsync())["enshrouded"].ShouldBe(ContainerState.Exited);
        (await ActivityAsync()).ShouldBe(
        [
            (ActivityAction.CombinationSwitchFailed, "Weekend", "Minecraft did not stop. Nothing was started."),
            (ActivityAction.ServerStopFailed, "Minecraft", "Docker gave up."),
            (ActivityAction.CombinationSwitched, "Weekend", "stopping Minecraft; starting Enshrouded"),
        ]);
    }

    [Fact]
    public async Task A_friend_needs_to_be_allowed_to_stop_what_stops_and_start_what_starts()
    {
        var minecraft = await AdoptAsync("Minecraft", ContainerState.Running);
        var enshrouded = await AdoptAsync("Enshrouded", ContainerState.Exited);
        await _services.StartContainerMonitorAsync();
        var weekend = await CombineAsync("Weekend", enshrouded);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        // A new friend may start every server, so not this one.
        await GrantAsync(friend, enshrouded, ServerPermissions.None);

        (await WithAsync(combinations => combinations.PreviewAsync(friend, weekend, Cancellation)))
            .Error.ShouldBe(ServerErrors.NotAllowed("Minecraft", ServerPermissions.StopRestart));
        await GrantAsync(friend, minecraft, ServerPermissions.StopRestart);
        (await WithAsync(combinations => combinations.SwitchAsync(friend, weekend, Cancellation)))
            .Error.ShouldBe(ServerErrors.NotAllowed("Enshrouded", ServerPermissions.Start));
        await GrantAsync(friend, enshrouded, ServerPermissions.Start);

        (await WithAsync(combinations => combinations.SwitchAsync(friend, weekend, Cancellation))).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(async () => (await StatesAsync())["enshrouded"] == ContainerState.Running);
        (await ActivityAsync())[^1].ShouldBe((ActivityAction.CombinationSwitched, "Weekend", "stopping Minecraft; starting Enshrouded"));
    }

    [Fact]
    public async Task Servers_that_do_not_fit_are_refused_but_the_owner_may_switch_anyway()
    {
        var minecraft = await AdoptAsync("Minecraft", ContainerState.Exited, plan: 8);
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited);
        await _services.StartContainerMonitorAsync();
        var weekend = await CombineAsync("Weekend", minecraft, valheim);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        var preview = (await WithAsync(combinations => combinations.PreviewAsync(_owner, weekend, Cancellation))).Value;
        preview.Fits.ShouldBeFalse();
        var refused = await WithAsync(combinations => combinations.SwitchAsync(_owner, weekend, Cancellation));
        refused.Error.ShouldBe(CombinationErrors.Exceeded("Weekend", MemorySize.FromGibibytes(12), MemorySize.FromGibibytes(10)));
        refused.Error!.Message.ShouldBe("The servers of Weekend are planned to use 12 GiB of RAM, but only 10 GiB is left for servers.");
        (await WithAsync(combinations => combinations.SwitchBeyondCapacityAsync(friend, weekend, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);

        (await WithAsync(combinations => combinations.SwitchBeyondCapacityAsync(_owner, weekend, Cancellation))).Succeeded.ShouldBeTrue();

        // Each start is recorded as it ends, after its server runs.
        await Eventually.TrueAsync(async () => (await StatesAsync()).Values.All(state => state == ContainerState.Running));
        await Eventually.TrueAsync(() => Switcher.Current is null && Operations.Find(minecraft.Id) is null && Operations.Find(valheim.Id) is null);
        var logged = await ActivityAsync();
        logged[^1].ShouldBe((ActivityAction.CombinationSwitched, "Weekend", "starting Minecraft, Valheim; beyond the planned RAM: they need 12 GiB, 10 GiB is left for servers"));

        // The second start no longer fit, as the first took the RAM.
        logged.ShouldContain((ActivityAction.ServerStarted, "Valheim", "beyond the planned RAM: it needs 4 GiB, 2 GiB was free"));
    }

    [Fact]
    public async Task One_switch_at_a_time_and_none_while_a_server_is_busy()
    {
        await AdoptAsync("Minecraft", ContainerState.Running);
        var enshrouded = await AdoptAsync("Enshrouded", ContainerState.Exited);
        var terraria = await AdoptAsync("Terraria", ContainerState.Exited);
        await _services.StartContainerMonitorAsync();
        var weekend = await CombineAsync("Weekend", enshrouded);
        var allOff = await CombineAsync("All off");
        _runtime.Stopping.Close();

        (await WithAsync(combinations => combinations.SwitchAsync(_owner, weekend, Cancellation))).Succeeded.ShouldBeTrue();
        await Eventually.TrueAsync(() => _runtime.Stopping.Waiting == 1);

        (await WithAsync(combinations => combinations.SwitchAsync(_owner, allOff, Cancellation))).Error.ShouldBe(CombinationErrors.Switching("Weekend"));
        _runtime.Stopping.Open();
        await Eventually.TrueAsync(() => Switcher.Current is null && Operations.Find(enshrouded.Id) is null);

        // Terraria is starting, so what runs is about to change.
        _runtime.Starting.Close();
        await using (var scope = _services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerControl>().StartAsync(_owner, terraria.Id, Cancellation)).Succeeded.ShouldBeTrue();
        }

        (await WithAsync(combinations => combinations.PreviewAsync(_owner, allOff, Cancellation)))
            .Error.ShouldBe(ServerErrors.Busy("Terraria", ServerOperation.Start));
        _runtime.Starting.Open();
    }

    [Fact]
    public async Task An_empty_combination_stops_everything_and_one_already_running_changes_nothing()
    {
        var minecraft = await AdoptAsync("Minecraft", ContainerState.Running);
        var valheim = await AdoptAsync("Valheim", ContainerState.Running);
        await _services.StartContainerMonitorAsync();
        var allOff = await CombineAsync("All off");
        var survival = await CombineAsync("Survival", minecraft);

        (await WithAsync(combinations => combinations.SwitchAsync(_owner, allOff, Cancellation))).Succeeded.ShouldBeTrue();
        await Eventually.TrueAsync(async () => (await StatesAsync()).Values.All(state => state == ContainerState.Exited));
        await Eventually.TrueAsync(() => Switcher.Current is null && Operations.Find(minecraft.Id) is null && Operations.Find(valheim.Id) is null);

        await using (var scope = _services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ServerControl>().StartAsync(_owner, minecraft.Id, Cancellation);
        }

        await Eventually.TrueAsync(async () => (await StatesAsync())["minecraft"] == ContainerState.Running && Operations.Find(minecraft.Id) is null);
        var before = (await ActivityAsync()).Count;

        var preview = (await WithAsync(combinations => combinations.PreviewAsync(_owner, survival, Cancellation))).Value;
        preview.ChangesAnything.ShouldBeFalse();
        (await WithAsync(combinations => combinations.SwitchAsync(_owner, survival, Cancellation))).Succeeded.ShouldBeTrue();
        (await ActivityAsync()).Count.ShouldBe(before);
    }

    [Fact]
    public async Task Refused_without_Docker_for_a_missing_container_and_for_servers_that_cannot_run_together()
    {
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited);
        var enshrouded = await AdoptAsync("Enshrouded", ContainerState.Exited);
        var palworld = await AdoptAsync("Palworld", state: null);
        await _services.StartContainerMonitorAsync();
        var weekend = await CombineAsync("Weekend", valheim, enshrouded);
        var party = await CombineAsync("Party", palworld);

        (await WithAsync(combinations => combinations.PreviewAsync(_owner, party, Cancellation))).Error.ShouldBe(CombinationErrors.Missing("Palworld"));

        // Put in one exclusive group since the combination was made.
        await using (var scope = _services.CreateScope())
        {
            var capacity = scope.ServiceProvider.GetRequiredService<ServerCapacity>();
            await capacity.SetExclusiveGroupAsync(_owner, valheim.Id, "Survival", Cancellation);
            await capacity.SetExclusiveGroupAsync(_owner, enshrouded.Id, "Survival", Cancellation);
        }

        (await WithAsync(combinations => combinations.SwitchAsync(_owner, weekend, Cancellation)))
            .Error.ShouldBe(CombinationErrors.GroupClash("Enshrouded", "Valheim", "Survival"));

        _services.Containers.BreakConnection();
        await Eventually.TrueAsync(() => !_services.Provider.GetRequiredService<ContainerMonitor>().IsAvailable);
        (await WithAsync(combinations => combinations.SwitchAsync(_owner, party, Cancellation))).Error.ShouldBe(CombinationErrors.DockerUnreachable);
        (await WithAsync(combinations => combinations.SwitchAsync(Actor.Anonymous, party, Cancellation))).Error.ShouldBe(ServerErrors.NotSignedIn);
        (await WithAsync(combinations => combinations.SwitchAsync(_owner, CombinationId.New(), Cancellation))).Error.ShouldBe(CombinationErrors.NotFound);
    }

    private ServerOperations Operations => _services.Provider.GetRequiredService<ServerOperations>();

    /// <summary>Adopts a server, with a container in the given state, or none if null, planned for some GiB, or the default if null.</summary>
    private async Task<ServerSummary> AdoptAsync(string name, ContainerState? state, int? plan = null)
    {
        var containerName = name.ToLowerInvariant();
        if (state is { } existing)
        {
            _services.Containers.Add(new SimulatedContainer(containerName, "games/" + containerName) { State = existing });
        }

        await using var scope = _services.CreateScope();
        var adopted = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, name, containerName, Cancellation)).Value;
        if (plan is { } gibibytes)
        {
            (await scope.ServiceProvider.GetRequiredService<ServerCapacity>().PlanForAsync(_owner, adopted.Id, MemorySize.FromGibibytes(gibibytes), Cancellation))
                .Succeeded.ShouldBeTrue();
        }

        return adopted;
    }

    private async Task<CombinationId> CombineAsync(string name, params ServerSummary[] servers) =>
        (await WithAsync(combinations => combinations.AddAsync(_owner, name, [.. servers.Select(server => server.Id)], Cancellation))).Value.Id;

    private async Task GrantAsync(Actor friend, ServerSummary server, ServerPermissions permissions)
    {
        await using var scope = _services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(_owner, friend.UserId!.Value, server.Id, permissions, Cancellation))
            .Succeeded.ShouldBeTrue();
    }

    private async Task<T> WithAsync<T>(Func<ServerCombinations, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ServerCombinations>());
    }

    private async Task<Dictionary<string, ContainerState>> StatesAsync() =>
        (await _services.Containers.ListAsync(Cancellation)).ToDictionary(container => container.Name, container => container.State);

    /// <summary>The entries about servers and combinations, the latest first.</summary>
    private async Task<List<(ActivityAction Action, string? Subject, string? Details)>> ActivityAsync() =>
        [.. (await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation))
            .Where(entry => entry.Action is (>= ActivityAction.ServerStarted and <= ActivityAction.ServerRestartFailed)
                or ActivityAction.CombinationSwitched or ActivityAction.CombinationSwitchFailed)
            .Select(entry => (entry.Action, entry.SubjectName, entry.Details))];
}

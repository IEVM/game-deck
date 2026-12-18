using GameDeck.Core.Activity;
using GameDeck.Core.Capacity;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Capacity;

/// <summary>
/// On a host with 16 GiB, of which the default limits keep 6 GiB back, so 10 GiB are left
/// for servers.
/// </summary>
public sealed partial class ServerCapacityTests : IAsyncLifetime
{
    private TestServices _services = null!;
    private GatedContainerRuntime _runtime = null!;
    private Actor _owner = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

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

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Running_paused_and_restarting_servers_count_at_what_they_are_planned_for()
    {
        await AdoptAsync("Minecraft", ContainerState.Running, plan: 3);
        await AdoptAsync("Valheim", ContainerState.Paused);
        await AdoptAsync("Enshrouded", ContainerState.Restarting, plan: 2);
        await AdoptAsync("Terraria", ContainerState.Exited, plan: 1);
        await AdoptAsync("Palworld");
        _services.Containers.Add(new SimulatedContainer("jellyfin", "jellyfin/jellyfin") { State = ContainerState.Running });

        var forecast = (await WithAsync(capacity => capacity.ForecastAsync(_owner, Cancellation))).Value;

        forecast.HostMemory.ShouldBe(Gib(16));
        forecast.Limits.ShouldBe(CapacityLimits.Default);
        forecast.ForServers.ShouldBe(Gib(10));
        forecast.Servers.Select(server => server.Name).ShouldBe(["Enshrouded", "Minecraft", "Valheim"]);

        // Valheim has no plan yet, so it counts as the default.
        forecast.Planned.ShouldBe(Gib(9));
        forecast.Free.ShouldBe(Gib(1));
    }

    [Fact]
    public async Task A_friend_starts_what_fits_and_is_refused_what_does_not()
    {
        await AdoptAsync("Minecraft", ContainerState.Running, plan: 6);
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited, plan: 4);
        var enshrouded = await AdoptAsync("Enshrouded", ContainerState.Exited, plan: 1);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        // Takes exactly what is left.
        (await ControlAsync(control => control.StartAsync(friend, valheim.Id, Cancellation))).Succeeded.ShouldBeTrue();
        await FinishedAsync(valheim);

        var refused = await ControlAsync(control => control.StartAsync(friend, enshrouded.Id, Cancellation));

        refused.Error.ShouldBe(CapacityErrors.Exceeded("Enshrouded", Gib(1), MemorySize.Zero));
        refused.Error!.Message.ShouldBe("Enshrouded is planned to use 1 GiB of RAM, but none is free. Stop another server first.");
        Operations.Find(enshrouded.Id).ShouldBeNull();
        (await StateOfAsync("enshrouded")).ShouldBe(ContainerState.Exited);
    }

    [Fact]
    public async Task The_owner_is_refused_too_but_may_start_beyond_the_forecast_and_it_is_logged()
    {
        await AdoptAsync("Minecraft", ContainerState.Running, plan: 8);
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited, plan: 4);

        var refused = await ControlAsync(control => control.StartAsync(_owner, valheim.Id, Cancellation));
        var started = await ControlAsync(control => control.StartBeyondCapacityAsync(_owner, valheim.Id, Cancellation));

        refused.Error.ShouldBe(CapacityErrors.Exceeded("Valheim", Gib(4), Gib(2)));
        refused.Error!.Message.ShouldBe("Valheim is planned to use 4 GiB of RAM, but only 2 GiB is free. Stop another server first.");
        started.Succeeded.ShouldBeTrue();
        await FinishedAsync(valheim);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.ServerStarted);
        logged.Details.ShouldBe("beyond the planned RAM: it needs 4 GiB, 2 GiB was free");

        (await WithAsync(capacity => capacity.ForecastAsync(_owner, Cancellation))).Value.Free.ShouldBe(Gib(-2));
    }

    [Fact]
    public async Task A_start_that_fits_is_not_noted_even_beyond_the_forecast()
    {
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited);

        (await ControlAsync(control => control.StartBeyondCapacityAsync(_owner, valheim.Id, Cancellation))).Succeeded.ShouldBeTrue();

        await FinishedAsync(valheim);
        (await LatestActivityAsync()).Details.ShouldBeNull();
    }

    [Fact]
    public async Task Only_the_owner_starts_beyond_the_forecast()
    {
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        var started = await ControlAsync(control => control.StartBeyondCapacityAsync(friend, valheim.Id, Cancellation));

        started.Error.ShouldBe(ServerErrors.OwnerOnly);
        Operations.Find(valheim.Id).ShouldBeNull();
    }

    [Fact]
    public async Task A_running_server_restarts_however_full_the_host_is_but_a_stopped_one_counts_as_a_start()
    {
        var minecraft = await AdoptAsync("Minecraft", ContainerState.Running, plan: 12);
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited);

        (await ControlAsync(control => control.RestartAsync(_owner, minecraft.Id, Cancellation))).Succeeded.ShouldBeTrue();
        await FinishedAsync(minecraft);

        var restarted = await ControlAsync(control => control.RestartAsync(_owner, valheim.Id, Cancellation));
        restarted.Error.ShouldBe(CapacityErrors.Exceeded("Valheim", Server.DefaultPlannedMemory, Gib(-2)));
    }

    [Fact]
    public async Task Stopping_needs_no_free_RAM()
    {
        var minecraft = await AdoptAsync("Minecraft", ContainerState.Running, plan: 12);
        _runtime.Listing.Close();

        // Docker is not asked for the forecast, which the closed gate would hold.
        var stopped = await ControlAsync(control => control.StopAsync(_owner, minecraft.Id, Cancellation)).WaitAsync(Eventually.Patience, Cancellation);

        stopped.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_start_still_in_progress_counts()
    {
        var minecraft = await AdoptAsync("Minecraft", ContainerState.Exited, plan: 6);
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited, plan: 6);
        _runtime.Starting.Close();

        (await ControlAsync(control => control.StartAsync(_owner, minecraft.Id, Cancellation))).Succeeded.ShouldBeTrue();
        await Eventually.TrueAsync(() => _runtime.Starting.Waiting == 1);

        // Docker has not started it yet, but the forecast counts it.
        (await StateOfAsync("minecraft")).ShouldBe(ContainerState.Exited);
        var refused = await ControlAsync(control => control.StartAsync(_owner, valheim.Id, Cancellation));
        refused.Error.ShouldBe(CapacityErrors.Exceeded("Valheim", Gib(6), Gib(4)));

        _runtime.Starting.Open();
        await FinishedAsync(minecraft);
    }

    [Fact]
    public async Task Two_starts_at_once_cannot_both_take_the_last_free_RAM()
    {
        var minecraft = await AdoptAsync("Minecraft", ContainerState.Exited, plan: 6);
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited, plan: 6);
        _runtime.Listing.Close();

        var first = ControlAsync(control => control.StartAsync(_owner, minecraft.Id, Cancellation));
        await Eventually.TrueAsync(() => _runtime.Listing.Waiting == 1);
        var second = ControlAsync(control => control.StartAsync(_owner, valheim.Id, Cancellation));
        _runtime.Listing.Open();

        (await first).Succeeded.ShouldBeTrue();
        (await second).Error.ShouldBe(CapacityErrors.Exceeded("Valheim", Gib(6), Gib(4)));
    }

    [Fact]
    public async Task Without_Docker_nothing_starts_and_the_forecast_says_why()
    {
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited);
        _services.Containers.BreakConnection();

        (await ControlAsync(control => control.StartAsync(_owner, valheim.Id, Cancellation))).Error.ShouldBe(CapacityErrors.HostUnreachable);
        (await WithAsync(capacity => capacity.ForecastAsync(_owner, Cancellation))).Error.ShouldBe(CapacityErrors.HostUnreachable);
        Operations.Find(valheim.Id).ShouldBeNull();
    }

    [Fact]
    public async Task The_owner_sets_the_limits_and_each_change_is_logged()
    {
        var first = new CapacityLimits(BaselineMode.Set, Gib(3), Gib(1));
        var second = new CapacityLimits(BaselineMode.Measured, MemorySize.FromMebibytes(2560), MemorySize.Zero);

        foreach (var limits in (CapacityLimits[])[first, second, second])
        {
            (await WithAsync(capacity => capacity.SetLimitsAsync(_owner, limits, Cancellation))).Succeeded.ShouldBeTrue();
        }

        (await LimitsAsync()).ShouldBe(second);
        var changes = (await ActivityAsync()).Where(entry => entry.Action == ActivityAction.CapacityLimitsChanged);
        changes.Select(entry => entry.Details).ShouldBe(["baseline measured, 2.5 GiB until it is, reserve 0 MiB", "baseline 3 GiB, reserve 1 GiB"]);
    }

    [Fact]
    public async Task Setting_the_defaults_again_changes_nothing()
    {
        (await WithAsync(capacity => capacity.SetLimitsAsync(_owner, CapacityLimits.Default, Cancellation))).Succeeded.ShouldBeTrue();

        (await LimitsAsync()).ShouldBeNull();
        (await ActivityAsync()).ShouldNotContain(entry => entry.Action == ActivityAction.CapacityLimitsChanged);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(1025, 0)]
    [InlineData(0, 1025)]
    public async Task Limits_below_nothing_or_beyond_1024_GiB_are_refused(int baseline, int reserve)
    {
        var limits = new CapacityLimits(BaselineMode.Set, Gib(baseline), Gib(reserve));

        (await WithAsync(capacity => capacity.SetLimitsAsync(_owner, limits, Cancellation))).Error.ShouldBe(CapacityErrors.InvalidLimits);
    }

    [Fact]
    public async Task A_baseline_neither_measured_nor_set_is_refused()
    {
        var limits = CapacityLimits.Default with { Mode = (BaselineMode)2 };

        (await WithAsync(capacity => capacity.SetLimitsAsync(_owner, limits, Cancellation))).Error.ShouldBe(CapacityErrors.InvalidLimits);
    }

    [Fact]
    public async Task The_measured_baseline_replaces_the_owners_once_there_is_one()
    {
        await AdoptAsync("Minecraft", ContainerState.Running, plan: 8);
        var valheim = await AdoptAsync("Valheim", ContainerState.Exited, plan: 3);

        var guessed = (await WithAsync(capacity => capacity.ForecastAsync(_owner, Cancellation))).Value;
        guessed.IsBaselineMeasured.ShouldBeFalse();
        guessed.Baseline.ShouldBe(Gib(4));
        (await ControlAsync(control => control.StartAsync(_owner, valheim.Id, Cancellation))).Error.ShouldBe(CapacityErrors.Exceeded("Valheim", Gib(3), Gib(2)));

        // Everything that is not a server used 3 GiB for the last hour; the measurement
        // holds until the minute ends.
        await MeasureAsync(Gib(3));
        _services.Time.Advance(TimeSpan.FromMinutes(1));

        var measured = (await WithAsync(capacity => capacity.ForecastAsync(_owner, Cancellation))).Value;
        measured.IsBaselineMeasured.ShouldBeTrue();
        measured.Baseline.ShouldBe(Gib(3));
        measured.Free.ShouldBe(Gib(3));
        (await ControlAsync(control => control.StartAsync(_owner, valheim.Id, Cancellation))).Succeeded.ShouldBeTrue();
        await FinishedAsync(valheim);
    }

    [Fact]
    public async Task The_owners_baseline_counts_while_set_with_the_measurement_beside_it()
    {
        await MeasureAsync(Gib(3));
        (await WithAsync(capacity => capacity.SetLimitsAsync(_owner, new CapacityLimits(BaselineMode.Set, Gib(5), Gib(2)), Cancellation))).Succeeded.ShouldBeTrue();

        var forecast = (await WithAsync(capacity => capacity.ForecastAsync(_owner, Cancellation))).Value;

        forecast.IsBaselineMeasured.ShouldBeFalse();
        forecast.Baseline.ShouldBe(Gib(5));
        forecast.MeasuredBaseline.ShouldBe(Gib(3));
        forecast.ForServers.ShouldBe(Gib(9));
    }

    [Fact]
    public async Task The_owner_plans_for_a_server_and_it_is_logged()
    {
        var valheim = await AdoptAsync("Valheim");
        valheim.PlannedMemory.ShouldBeNull();
        valheim.MemoryToPlanFor.ShouldBe(Server.DefaultPlannedMemory);

        (await PlanForAsync(_owner, valheim.Id, Gib(6))).Succeeded.ShouldBeTrue();
        (await PlanForAsync(_owner, valheim.Id, Gib(6))).Succeeded.ShouldBeTrue();
        (await ServerAsync(valheim)).MemoryToPlanFor.ShouldBe(Gib(6));

        (await PlanForAsync(_owner, valheim.Id, null)).Succeeded.ShouldBeTrue();
        (await ServerAsync(valheim)).PlannedMemory.ShouldBeNull();

        var planned = (await ActivityAsync()).Where(entry => entry.Action == ActivityAction.ServerMemoryPlanned).ToList();
        planned.Select(entry => entry.Details).ShouldBe(["4 GiB, the default", "6 GiB"]);
        planned.ShouldAllBe(entry => entry.SubjectName == "Valheim");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1025)]
    public async Task Plans_for_nothing_or_beyond_1024_GiB_are_refused(int gibibytes)
    {
        var valheim = await AdoptAsync("Valheim");

        (await PlanForAsync(_owner, valheim.Id, Gib(gibibytes))).Error.ShouldBe(CapacityErrors.InvalidPlan);
    }

    [Fact]
    public async Task Only_the_owner_changes_the_plan_and_the_limits()
    {
        var valheim = await AdoptAsync("Valheim");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        (await PlanForAsync(friend, valheim.Id, Gib(6))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(capacity => capacity.SetLimitsAsync(friend, CapacityLimits.Default, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await PlanForAsync(_owner, ServerId.New(), Gib(6))).Error.ShouldBe(ServerErrors.NotFound);
    }

    [Fact]
    public async Task Everyone_signed_in_sees_the_most_RAM_each_server_used_in_30_days()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var valheim = await AdoptAsync("Valheim");
        await AdoptAsync("Palworld");
        var now = _services.Time.GetUtcNow();
        await _services.Provider.GetRequiredService<IUsageHistory>().AddAsync(
        [
            ServerMinute(now.AddDays(-30).AddMinutes(-1), minecraft.Id, Gib(12).Bytes),
            ServerMinute(now.AddDays(-30), minecraft.Id, Gib(6).Bytes),
            ServerMinute(now.AddMinutes(-1), minecraft.Id, Gib(5).Bytes),
            ServerMinute(now.AddMinutes(-1), valheim.Id, MemorySize.FromMebibytes(2560).Bytes),
        ], Cancellation);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        var peaks = (await WithAsync(capacity => capacity.ListPeaksAsync(friend, Cancellation))).Value;

        peaks.ShouldBe(new Dictionary<ServerId, MemorySize> { [minecraft.Id] = Gib(6), [valheim.Id] = MemorySize.FromMebibytes(2560) }, ignoreOrder: true);
        (await WithAsync(capacity => capacity.ListPeaksAsync(Actor.Anonymous, Cancellation))).Error.ShouldBe(ServerErrors.NotSignedIn);
    }

    [Fact]
    public async Task Everyone_signed_in_sees_the_forecast_and_nobody_else()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        (await WithAsync(capacity => capacity.ForecastAsync(friend, Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(capacity => capacity.ForecastAsync(Actor.Anonymous, Cancellation))).Error.ShouldBe(ServerErrors.NotSignedIn);
    }

    private static MemorySize Gib(int gibibytes) => MemorySize.FromGibibytes(gibibytes);

    private static UsageMinute ServerMinute(DateTimeOffset at, ServerId server, double peak) =>
        new(at, server, new UsageFigure(peak / 2, peak, TimeSpan.FromMinutes(1)), null);

    /// <summary>Keeps an hour of minutes in which everything that is not a server used that much.</summary>
    private Task MeasureAsync(MemorySize rest)
    {
        var now = _services.Time.GetUtcNow();
        var figure = new UsageFigure(rest.Bytes, rest.Bytes, TimeSpan.FromMinutes(1));
        return _services.Provider.GetRequiredService<IUsageHistory>().AddAsync(
            [.. Enumerable.Range(1, BaselineMeasurement.LeastMinutes).Select(minute => new UsageMinute(now.AddMinutes(-minute), null, figure, null, figure))],
            Cancellation);
    }

    private ServerOperations Operations => _services.Provider.GetRequiredService<ServerOperations>();

    /// <summary>
    /// Adopts a server, with a container in the given state, or none if null, planned for
    /// some GiB, or the default if null, and in an exclusive group, if one is given.
    /// </summary>
    private async Task<ServerSummary> AdoptAsync(string name, ContainerState? state = null, int? plan = null, string? group = null)
    {
        var containerName = name.ToLowerInvariant();
        if (state is { } existing)
        {
            _services.Containers.Add(new SimulatedContainer(containerName, "games/" + containerName) { State = existing });
        }

        await using var scope = _services.CreateScope();
        var servers = scope.ServiceProvider.GetRequiredService<ServerManagement>();
        var adopted = (await servers.AdoptAsync(_owner, name, containerName, Cancellation)).Value;
        if (plan is { } gibibytes)
        {
            (await PlanForAsync(_owner, adopted.Id, Gib(gibibytes))).Succeeded.ShouldBeTrue();
        }

        if (group is not null)
        {
            (await GroupAsync(_owner, adopted.Id, group)).Succeeded.ShouldBeTrue();
        }

        return adopted;
    }

    private Task<Result> PlanForAsync(Actor actor, ServerId id, MemorySize? memory) =>
        WithAsync(capacity => capacity.PlanForAsync(actor, id, memory, Cancellation));

    private async Task<T> WithAsync<T>(Func<ServerCapacity, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ServerCapacity>());
    }

    private async Task<Result> ControlAsync(Func<ServerControl, Task<Result>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ServerControl>());
    }

    private async Task<ServerSummary> ServerAsync(ServerSummary server)
    {
        await using var scope = _services.CreateScope();
        var all = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().ListAsync(_owner, Cancellation)).Value;
        return all.Single(found => found.Id == server.Id);
    }

    private Task FinishedAsync(ServerSummary server) => Eventually.TrueAsync(() => Operations.Find(server.Id) is null);

    private async Task<ContainerState> StateOfAsync(string containerName) =>
        (await _services.Containers.ListAsync(Cancellation)).Single(container => container.Name == containerName).State;

    private Task<CapacityLimits?> LimitsAsync() =>
        _services.Provider.GetRequiredService<ICapacityLimitsStore>().FindAsync(Cancellation);

    private async Task<IReadOnlyList<ActivityEntry>> ActivityAsync() =>
        await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation);

    private async Task<ActivityEntry> LatestActivityAsync() => (await ActivityAsync())[0];
}

using GameDeck.Core.Activity;
using GameDeck.Core.Capacity;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Capacity;

public sealed class ServerCapacityTests : IAsyncLifetime
{
    private TestServices _services = null!;
    private Actor _owner = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _owner = await _services.CreateOwnerAsync();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task The_owner_sets_the_limits_and_each_change_is_logged()
    {
        var first = new CapacityLimits(Gib(3), Gib(1));
        var second = new CapacityLimits(MemorySize.FromMebibytes(2560), MemorySize.Zero);

        foreach (var limits in (CapacityLimits[])[first, second, second])
        {
            (await WithAsync(capacity => capacity.SetLimitsAsync(_owner, limits, Cancellation))).Succeeded.ShouldBeTrue();
        }

        (await LimitsAsync()).ShouldBe(second);
        var changes = (await ActivityAsync()).Where(entry => entry.Action == ActivityAction.CapacityLimitsChanged);
        changes.Select(entry => entry.Details).ShouldBe(["baseline 2.5 GiB, reserve 0 MiB", "baseline 3 GiB, reserve 1 GiB"]);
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
        var limits = new CapacityLimits(Gib(baseline), Gib(reserve));

        (await WithAsync(capacity => capacity.SetLimitsAsync(_owner, limits, Cancellation))).Error.ShouldBe(CapacityErrors.InvalidLimits);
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

    private static MemorySize Gib(int gibibytes) => MemorySize.FromGibibytes(gibibytes);

    private async Task<ServerSummary> AdoptAsync(string name)
    {
        await using var scope = _services.CreateScope();
        var servers = scope.ServiceProvider.GetRequiredService<ServerManagement>();
        return (await servers.AdoptAsync(_owner, name, name.ToLowerInvariant(), Cancellation)).Value;
    }

    private Task<Result> PlanForAsync(Actor actor, ServerId id, MemorySize? memory) =>
        WithAsync(capacity => capacity.PlanForAsync(actor, id, memory, Cancellation));

    private async Task<T> WithAsync<T>(Func<ServerCapacity, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ServerCapacity>());
    }

    private async Task<ServerSummary> ServerAsync(ServerSummary server)
    {
        await using var scope = _services.CreateScope();
        var all = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().ListAsync(_owner, Cancellation)).Value;
        return all.Single(found => found.Id == server.Id);
    }

    private Task<CapacityLimits?> LimitsAsync() =>
        _services.Provider.GetRequiredService<ICapacityLimitsStore>().FindAsync(Cancellation);

    private async Task<IReadOnlyList<ActivityEntry>> ActivityAsync() =>
        await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation);
}

using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Usage;

public sealed class UsageHistoryReaderTests : IAsyncLifetime
{
    // The test services' clock starts at 12:00 UTC; it is moved on to 12:30:20.
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 12, 30, 20, TimeSpan.Zero);

    private TestServices _services = null!;
    private ServerId _minecraft;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IUsageHistory History => _services.Provider.GetRequiredService<IUsageHistory>();

    private UsageHistoryReader Reader => _services.Provider.GetRequiredService<UsageHistoryReader>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _services.Time.SetUtcNow(_now);
        var minecraft = new Server(ServerId.New(), "Minecraft", "minecraft", _now);
        await _services.Provider.GetRequiredService<IServerStore>().AddAsync(minecraft, Cancellation);
        _minecraft = minecraft.Id;
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Has_every_step_up_to_the_last_minute_that_can_be_kept()
    {
        var steps = await Reader.ReadAsync(UsageRange.Hour, Cancellation);

        // 12:30 is under way, so 12:29 is the last minute; an hour of minutes before it.
        steps.Count.ShouldBe(60);
        steps[0].At.ShouldBe(At(11, 30));
        steps[^1].At.ShouldBe(At(12, 29));
        steps.ShouldAllBe(step => step.Host == null && step.Servers.Count == 0);
    }

    [Fact]
    public async Task Each_step_combines_its_minutes_by_the_time_they_cover()
    {
        await History.AddAsync(
        [
            Minute(At(12, 0), null, memory: 8, cpu: 10, seconds: 60),
            Minute(At(12, 0), _minecraft, memory: 4, cpu: 5, seconds: 60),
            Minute(At(12, 1), null, memory: 12, cpu: 70, seconds: 30),
            Minute(At(12, 4), null, memory: 9, cpu: null, seconds: 60),
            // Not yet in a step: 12:30 is under way.
            Minute(At(12, 30), null, memory: 30, cpu: 100, seconds: 20),
        ], Cancellation);

        var steps = await Reader.ReadAsync(UsageRange.Day, Cancellation);

        // Five-minute steps, the last starting at 12:25.
        steps.Count.ShouldBe(288);
        steps[^1].At.ShouldBe(At(12, 25));
        steps[^1].Host.ShouldBeNull();

        var noon = steps.Single(step => step.At == At(12, 0));
        noon.Host.ShouldNotBeNull();
        // (8 × 60 + 12 × 30 + 9 × 60) / 150; the CPU only where it was measured.
        noon.Host.Memory.ShouldBe(new UsageFigure(9.2, 12, TimeSpan.FromSeconds(150)));
        noon.Host.Cpu.ShouldBe(new UsageFigure(30, 70, TimeSpan.FromSeconds(90)));
        noon.Servers.Keys.ShouldBe([_minecraft]);
        noon.Servers[_minecraft].Memory.Average.ShouldBe(4);
        steps.Single(step => step.At == At(11, 55)).Servers.ShouldBeEmpty();
    }

    [Fact]
    public async Task Steps_start_on_whole_multiples_of_their_length()
    {
        var steps = await Reader.ReadAsync(UsageRange.Month, Cancellation);

        steps.Count.ShouldBe(360);
        steps[^1].At.ShouldBe(At(12, 0));
        steps[0].At.ShouldBe(At(12, 0) - (UsageRange.Month.Step * 359));
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 14, hour, minute, 0, TimeSpan.Zero);

    private static UsageMinute Minute(DateTimeOffset at, ServerId? server, double memory, double? cpu, int seconds) => new(
        at,
        server,
        new UsageFigure(memory, memory, TimeSpan.FromSeconds(seconds)),
        cpu is { } percent ? new UsageFigure(percent, percent, TimeSpan.FromSeconds(seconds)) : null);
}

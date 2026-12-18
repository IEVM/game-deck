using GameDeck.Core.Capacity;
using GameDeck.Core.Usage;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Capacity;

public sealed class BaselineMeasurementTests : IAsyncLifetime
{
    private TestServices _services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IUsageHistory History => _services.Provider.GetRequiredService<IUsageHistory>();

    private BaselineMeasurement Measurement => _services.Provider.GetRequiredService<BaselineMeasurement>();

    private DateTimeOffset Now => _services.Time.GetUtcNow();

    public async ValueTask InitializeAsync() => _services = await TestServices.StartAsync();

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Is_what_the_rest_used_in_99_of_100_minutes_of_the_last_7_days()
    {
        // 98 quiet minutes, one with a backup and one odd one, over the last week.
        await AddAsync(Enumerable.Range(1, 98).Select(minute => (TimeSpan.FromMinutes(minute * 100), Gib(3))));
        await AddAsync([(TimeSpan.FromDays(2), Gib(5)), (TimeSpan.FromDays(3), Gib(20))]);

        // Before the week, and minutes without Docker: neither counts.
        await AddAsync([(BaselineMeasurement.Window + TimeSpan.FromMinutes(1), Gib(30))]);
        await History.AddAsync([Minute(TimeSpan.FromMinutes(1), rest: null)], Cancellation);

        (await Measurement.ReadAsync(Cancellation)).ShouldBe(MemorySize.FromGibibytes(5));
    }

    [Fact]
    public async Task Needs_an_hour_of_minutes()
    {
        await AddAsync(Enumerable.Range(1, BaselineMeasurement.LeastMinutes - 1).Select(minute => (TimeSpan.FromMinutes(minute), Gib(3))));

        (await Measurement.ReadAsync(Cancellation)).ShouldBeNull();
    }

    [Fact]
    public async Task Holds_until_the_minute_ends()
    {
        await AddAsync(Enumerable.Range(1, BaselineMeasurement.LeastMinutes).Select(minute => (TimeSpan.FromMinutes(minute), Gib(3))));
        (await Measurement.ReadAsync(Cancellation)).ShouldBe(MemorySize.FromGibibytes(3));

        // Each minute is only kept once it has ended, so none can be added meanwhile.
        await AddAsync([(TimeSpan.FromMinutes(1) - TimeSpan.FromSeconds(1), Gib(10))]);
        _services.Time.Advance(TimeSpan.FromSeconds(59));
        (await Measurement.ReadAsync(Cancellation)).ShouldBe(MemorySize.FromGibibytes(3));

        _services.Time.Advance(TimeSpan.FromSeconds(1));
        (await Measurement.ReadAsync(Cancellation)).ShouldBe(MemorySize.FromGibibytes(10));
    }

    private static double Gib(decimal gibibytes) => MemorySize.FromGibibytes(gibibytes).Bytes;

    private Task AddAsync(IEnumerable<(TimeSpan Ago, double Used)> minutes) =>
        History.AddAsync([.. minutes.Select(each => Minute(each.Ago, each.Used))], Cancellation);

    private UsageMinute Minute(TimeSpan ago, double? rest) => new(
        Now - ago,
        null,
        new UsageFigure(Gib(20), Gib(20), TimeSpan.FromMinutes(1)),
        null,
        rest is { } bytes ? new UsageFigure(bytes, bytes, TimeSpan.FromMinutes(1)) : null);
}

using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

public sealed class UsageHistoryTests : IAsyncLifetime
{
    private TestServices _services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IUsageHistory History => _services.Provider.GetRequiredService<IUsageHistory>();

    private DateTimeOffset Now => _services.Time.GetUtcNow();

    public async ValueTask InitializeAsync() => _services = await TestServices.StartAsync();

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Lists_the_minutes_from_a_time_on_oldest_first_as_they_were_kept()
    {
        var server = await AddServerAsync("minecraft");
        var host = new UsageMinute(
            Now,
            null,
            new UsageFigure(8e9, 9e9, TimeSpan.FromSeconds(60)),
            new UsageFigure(31.5, 80, TimeSpan.FromSeconds(50)),
            new UsageFigure(5e9, 5.5e9, TimeSpan.FromSeconds(40)));
        var started = new UsageMinute(Now, server, new UsageFigure(2e9, 2e9, TimeSpan.FromSeconds(10)), null);
        var earlier = host with { Minute = Now.AddMinutes(-1) };
        var tooEarly = host with { Minute = Now.AddMinutes(-2) };

        await History.AddAsync([host, started], Cancellation);
        await History.AddAsync([tooEarly, earlier], Cancellation);

        (await History.ListAsync(Now.AddMinutes(-1), Cancellation)).ShouldBe([earlier, host, started]);
    }

    [Fact]
    public async Task Lists_the_hosts_minutes_from_a_time_on_without_the_servers()
    {
        var server = await AddServerAsync("minecraft");
        await History.AddAsync([Minute(Now.AddMinutes(-2), null), Minute(Now.AddMinutes(-1), server), Minute(Now.AddMinutes(-1), null), Minute(Now, null)], Cancellation);

        (await History.ListHostAsync(Now.AddMinutes(-1), Cancellation)).ShouldBe([Minute(Now.AddMinutes(-1), null), Minute(Now, null)]);
    }

    [Fact]
    public async Task Lists_each_servers_highest_reading_from_a_time_on()
    {
        var minecraft = await AddServerAsync("minecraft");
        var valheim = await AddServerAsync("valheim");
        await AddServerAsync("palworld");
        await History.AddAsync(
        [
            Peak(Now.AddMinutes(-2), minecraft, 9e9),
            Peak(Now.AddMinutes(-1), minecraft, 6e9),
            Peak(Now, minecraft, 7e9),
            Peak(Now, valheim, 3e9),
            Peak(Now, null, 20e9),
        ], Cancellation);

        var peaks = await History.ListPeaksAsync(Now.AddMinutes(-1), Cancellation);

        peaks.ShouldBe(new Dictionary<ServerId, double> { [minecraft] = 7e9, [valheim] = 3e9 }, ignoreOrder: true);
    }

    [Fact]
    public async Task Deletes_the_minutes_before_a_time()
    {
        UsageMinute[] minutes = [.. Enumerable.Range(0, 3).Select(minute => Minute(Now.AddMinutes(minute), null))];
        await History.AddAsync(minutes, Cancellation);

        await History.DeleteBeforeAsync(Now.AddMinutes(1), Cancellation);

        (await History.ListAsync(DateTimeOffset.MinValue, Cancellation)).ShouldBe(minutes[1..]);
    }

    [Fact]
    public async Task A_servers_minutes_go_when_it_is_removed()
    {
        var minecraft = await AddServerAsync("minecraft");
        var valheim = await AddServerAsync("valheim");
        await History.AddAsync([Minute(Now, null), Minute(Now, minecraft), Minute(Now, valheim)], Cancellation);

        await _services.Provider.GetRequiredService<IServerStore>().RemoveAsync(minecraft, Cancellation);

        (await History.ListAsync(Now, Cancellation)).Select(minute => minute.Server).ShouldBe([null, valheim]);
    }

    [Fact]
    public async Task Leaves_out_the_minutes_of_a_server_removed_meanwhile()
    {
        var removed = ServerId.New();

        await History.AddAsync([Minute(Now, null), Minute(Now, removed)], Cancellation);

        (await History.ListAsync(Now, Cancellation)).ShouldHaveSingleItem().Server.ShouldBeNull();
    }

    private static UsageMinute Minute(DateTimeOffset at, ServerId? server) =>
        new(at, server, new UsageFigure(1e9, 1e9, TimeSpan.FromMinutes(1)), new UsageFigure(10, 10, TimeSpan.FromMinutes(1)));

    private static UsageMinute Peak(DateTimeOffset at, ServerId? server, double peak) =>
        new(at, server, new UsageFigure(peak / 2, peak, TimeSpan.FromMinutes(1)), null);

    private async Task<ServerId> AddServerAsync(string containerName)
    {
        var server = new Server(ServerId.New(), containerName, containerName, Now);
        await _services.Provider.GetRequiredService<IServerStore>().AddAsync(server, Cancellation);
        return server.Id;
    }
}

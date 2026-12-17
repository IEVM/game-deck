using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Servers;

public sealed class ServerLogsTests : IAsyncLifetime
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
    public async Task The_owner_reads_the_recent_lines_and_then_new_ones_until_the_server_stops()
    {
        var server = await AdoptAsync("minecraft", running: true);
        for (var number = 1; number <= ServerLogs.RecentLines + 100; number++)
        {
            _services.Containers.WriteLog("minecraft", $"line {number}");
        }

        var log = await WithAsync(logs => logs.FollowAsync(_owner, server.Id, Cancellation));
        var reading = ReadToEndAsync(log.Value.Lines);
        _services.Containers.WriteLog("minecraft", "anna joined the game");
        await _services.Containers.StopAsync("minecraft", Cancellation);

        log.Value.Server.ShouldBe(server);
        var lines = await reading.WaitAsync(Eventually.Patience, Cancellation);
        lines.Count.ShouldBe(ServerLogs.RecentLines + 1);
        lines[0].ShouldBe("line 101");
        lines[^1].ShouldBe("anna joined the game");
    }

    [Fact]
    public async Task Reading_the_logs_needs_the_Logs_permission()
    {
        var server = await AdoptAsync("minecraft", running: true);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        (await WithAsync(logs => logs.FollowAsync(friend, server.Id, Cancellation))).Error.ShouldBe(ServerErrors.NotAllowed("minecraft", ServerPermissions.Logs));
        (await WithAsync(logs => logs.FollowAsync(Actor.Anonymous, server.Id, Cancellation))).Error.ShouldBe(ServerErrors.NotSignedIn);

        await using (var scope = _services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(_owner, friend.UserId!.Value, server.Id, ServerPermissions.Logs, Cancellation);
        }

        (await WithAsync(logs => logs.FollowAsync(friend, server.Id, Cancellation))).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_server_no_longer_in_the_panel_is_not_found()
    {
        var log = await WithAsync(logs => logs.FollowAsync(_owner, ServerId.New(), Cancellation));

        log.Error.ShouldBe(ServerErrors.NotFound);
    }

    [Fact]
    public async Task A_server_whose_container_is_gone_has_no_logs()
    {
        var server = await AdoptAsync("terraria", running: false);
        _services.Containers.Remove("terraria");

        var log = await WithAsync(logs => logs.FollowAsync(_owner, server.Id, Cancellation));

        log.Error.ShouldBe(ContainerErrors.NotFound("terraria"));
    }

    [Fact]
    public async Task A_server_on_one_of_GameDecks_own_containers_has_no_logs()
    {
        var server = await AdoptAsync("gamedeck-updater-1", running: false);
        _services.Containers.Remove("gamedeck-updater-1");
        _services.Containers.Add(new SimulatedContainer("gamedeck-updater-1", "docker:cli") { State = ContainerState.Running, IsPartOfGameDeck = true });

        var log = await WithAsync(logs => logs.FollowAsync(_owner, server.Id, Cancellation));

        log.Error.ShouldBe(ContainerErrors.PartOfGameDeck("gamedeck-updater-1"));
    }

    private async Task<ServerSummary> AdoptAsync(string containerName, bool running)
    {
        _services.Containers.Add(new SimulatedContainer(containerName, "itzg/minecraft-server")
        {
            State = running ? ContainerState.Running : ContainerState.Exited,
        });

        await using var scope = _services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, containerName, containerName, Cancellation)).Value;
    }

    private async Task<Result<ServerLog>> WithAsync(Func<ServerLogs, Task<Result<ServerLog>>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ServerLogs>());
    }

    private static async Task<List<string>> ReadToEndAsync(IAsyncEnumerable<string> lines)
    {
        var read = new List<string>();
        await foreach (var line in lines)
        {
            read.Add(line);
        }

        return read;
    }
}

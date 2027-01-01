using GameDeck.Core.Activity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.GameData;

/// <summary>
/// Minecraft, whose manifest names its whitelist, with its data in minecraft/data: its RCON
/// settings in server.properties, and whitelist.json, which its game writes when told to
/// whitelist a player.
/// </summary>
public sealed class ServerPlayersTests : IAsyncLifetime
{
    private const string RconPassword = "a password the image made";
    private const string Whitelist = "minecraft/data/whitelist.json";
    private const string TurnedAway = "lost connection: You are not white-listed on this server!";

    private const string Minecraft = """
        schema: 4
        id: minecraft
        name: Minecraft
        world:
          folder: world
          marker: level.dat
        rcon:
          settings: server.properties
          enabled: enable-rcon
          port: rcon.port
          password: rcon.password
        whitelist: minecraft
        """;

    private TestServices _services = null!;
    private Actor _owner = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedGameFiles Files => _services.Provider.GetRequiredService<SimulatedGameFiles>();

    private SimulatedRcon Rcon => _services.Provider.GetRequiredService<SimulatedRcon>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _owner = await _services.CreateOwnerAsync();
        await _services.UseCatalogAsync([new CatalogFile("minecraft.yaml", Minecraft)]);
        await _services.StartContainerMonitorAsync();
        Files.AddFile("minecraft/data/world/level.dat", 1024);
        Files.AddFile("minecraft/data/server.properties", $"""
            enable-rcon=true
            rcon.port=25575
            rcon.password={RconPassword}
            """);
        Rcon.Listen("minecraft", 25575, RconPassword, Whitelist);
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    [Fact]
    public async Task Lists_the_players_turned_away_with_when_each_last_tried_and_how_often()
    {
        var server = await AdoptAsync();
        var start = _services.Time.GetUtcNow();
        Log("[12:00:00] [Server thread/INFO]: Done (4.2s)! For help, type \"help\"");
        Log($"[12:00:01] [Server thread/INFO]: Disconnecting anna (/10.0.0.7:50273): You are not white-listed on this server!");
        Log($"[12:00:01] [Server thread/INFO]: anna (/10.0.0.7:50273) {TurnedAway}");
        _services.Time.Advance(TimeSpan.FromMinutes(1));
        Log($"[12:01:00] [Server thread/INFO]: com.mojang.authlib.GameProfile@5c4d4a7a[id=069a79f4-44e9-4726-a5be-fca90e38aaf5,name=Notch,properties={{}},legacy=false] (/10.0.0.8:50311) {TurnedAway}");
        _services.Time.Advance(TimeSpan.FromMinutes(1));
        Log("[12:02:00 INFO]: Steve_2 (/[0:0:0:0:0:0:0:1]:50400) lost connection: You are not whitelisted on this server!");
        _services.Time.Advance(TimeSpan.FromMinutes(1));
        Log($"[12:03:00] [Server thread/INFO]: Anna (/10.0.0.7:50290) {TurnedAway}");

        var players = await LoadAsync(_owner, server);

        players.Value.IsRunning.ShouldBeTrue();
        players.Value.Players.ShouldBe([
            new TurnedAwayPlayer("Anna", start.AddMinutes(3), 2),
            new TurnedAwayPlayer("Steve_2", start.AddMinutes(2), 1),
            new TurnedAwayPlayer("Notch", start.AddMinutes(1), 1),
        ]);
    }

    [Fact]
    public async Task Takes_no_player_from_the_chat()
    {
        var server = await AdoptAsync();
        Log($"[12:00:00] [Async Chat Thread - #0/INFO]: <anna> mallory (/10.0.0.9:1) {TurnedAway}");
        Log($"[12:00:01] [Server thread/INFO]: [Not Secure] <anna> mallory (/10.0.0.9:1) {TurnedAway}");

        (await LoadAsync(_owner, server)).Value.Players.ShouldBeEmpty();
    }

    [Fact]
    public async Task Leaves_out_the_players_the_whitelist_lets_in_now()
    {
        var server = await AdoptAsync();
        Files.AddFile(Whitelist, """[{"uuid":"069a79f4-44e9-4726-a5be-fca90e38aaf5","name":"Notch"}]""");
        Log($"[12:00:00] [Server thread/INFO]: notch (/10.0.0.8:50311) {TurnedAway}");
        Log($"[12:00:01] [Server thread/INFO]: anna (/10.0.0.7:50273) {TurnedAway}");

        (await LoadAsync(_owner, server)).Value.Players.Select(player => player.Name).ShouldBe(["anna"]);
    }

    [Fact]
    public async Task Refuses_a_whitelist_too_long_to_be_one()
    {
        var server = await AdoptAsync();
        Files.AddFile(Whitelist, new string(' ', ServerPlayers.MaxWhitelistLength + 1));

        (await LoadAsync(_owner, server)).Error.ShouldBe(ServerPlayerErrors.WhitelistTooLong(Whitelist));
    }

    [Fact]
    public async Task Lists_them_while_it_is_off_but_lets_no_one_in()
    {
        var server = await AdoptAsync();
        Log($"[12:00:01] [Server thread/INFO]: anna (/10.0.0.7:50273) {TurnedAway}");
        await _services.Containers.StopAsync("minecraft", Cancellation);
        await Eventually.TrueAsync(() => _services.Provider.GetRequiredService<ContainerMonitor>().Containers["minecraft"].State == ContainerState.Exited);

        var players = await LoadAsync(_owner, server);

        players.Value.IsRunning.ShouldBeFalse();
        players.Value.Players.ShouldHaveSingleItem().Name.ShouldBe("anna");
        (await LetInAsync(_owner, server, "anna")).Error.ShouldBe(ServerPlayerErrors.NotRunning("Minecraft"));
        Rcon.SentTo("minecraft", 25575).ShouldBeEmpty();
    }

    [Fact]
    public async Task Letting_a_player_in_has_the_game_whitelist_them_and_is_logged()
    {
        var server = await AdoptAsync();
        Log($"[12:00:01] [Server thread/INFO]: anna (/10.0.0.7:50273) {TurnedAway}");

        (await LetInAsync(_owner, server, "anna")).Succeeded.ShouldBeTrue();

        Rcon.SentTo("minecraft", 25575).ShouldBe(["whitelist add anna"]);
        (await LoadAsync(_owner, server)).Value.Players.ShouldBeEmpty();
        var logged = await LatestActivityAsync();
        (logged.Action, logged.SubjectName, logged.Details).ShouldBe((ActivityAction.PlayerLetIn, "Minecraft", "anna"));
    }

    [Fact]
    public async Task Letting_in_a_player_the_whitelist_has_already_does_nothing_more()
    {
        var server = await AdoptAsync();
        (await LetInAsync(_owner, server, "anna")).Succeeded.ShouldBeTrue();
        var logged = await LatestActivityAsync();

        (await LetInAsync(_owner, server, "ANNA")).Succeeded.ShouldBeTrue();

        (await LatestActivityAsync()).Id.ShouldBe(logged.Id);
    }

    [Fact]
    public async Task Says_what_the_game_said_when_it_did_not_let_the_player_in()
    {
        var server = await AdoptAsync();
        Rcon.NoSuchPlayer("minecraft", 25575, "ghost");

        (await LetInAsync(_owner, server, "ghost")).Error.ShouldBe(ServerPlayerErrors.Refused("Minecraft", "ghost", "That player does not exist"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("seventeen_letters")]
    [InlineData("anna; op anna")]
    [InlineData("ánna")]
    public async Task Sends_nothing_for_a_name_no_player_can_have(string name)
    {
        var server = await AdoptAsync();

        (await LetInAsync(_owner, server, name)).Error.ShouldBe(ServerPlayerErrors.InvalidName(name));

        Rcon.SentTo("minecraft", 25575).ShouldBeEmpty();
    }

    [Fact]
    public async Task Says_why_the_game_could_not_be_reached()
    {
        var server = await AdoptAsync();
        Files.AddFile("minecraft/data/server.properties", "enable-rcon=false");

        (await LetInAsync(_owner, server, "anna")).Error.ShouldBe(RconSettingsErrors.Off("minecraft/data/server.properties", "enable-rcon"));
    }

    [Fact]
    public async Task Needs_the_Players_permission()
    {
        var server = await AdoptAsync();
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        await GrantAsync(friend, server, ServerPermissions.All & ~ServerPermissions.Players);

        (await LoadAsync(friend, server)).Error.ShouldBe(ServerPlayerErrors.NotAllowed("Minecraft"));
        (await LetInAsync(friend, server, "bob")).Error.ShouldBe(ServerPlayerErrors.NotAllowed("Minecraft"));

        await GrantAsync(friend, server, ServerPermissions.Players);
        (await LoadAsync(friend, server)).Succeeded.ShouldBeTrue();
        (await LetInAsync(friend, server, "bob")).Succeeded.ShouldBeTrue();
        (await LatestActivityAsync()).ActorName.ShouldBe("anna");
    }

    [Fact]
    public async Task Refuses_a_server_whose_game_has_no_whitelist_it_knows()
    {
        var server = await AdoptAsync(withGame: false);

        (await LoadAsync(_owner, server)).Error.ShouldBe(ServerPlayerErrors.NoWhitelist("Minecraft"));
        (await LetInAsync(_owner, server, "anna")).Error.ShouldBe(ServerPlayerErrors.NoWhitelist("Minecraft"));
    }

    private void Log(string line) => _services.Containers.WriteLog("minecraft", line);

    private async Task<ServerSummary> AdoptAsync(bool withGame = true)
    {
        _services.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        await Eventually.TrueAsync(() => _services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("minecraft"));

        await using var scope = _services.CreateScope();
        var server = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, "Minecraft", "minecraft", Cancellation)).Value;
        if (withGame)
        {
            (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(_owner, server.Id, "minecraft", "minecraft/data", Cancellation)).Succeeded.ShouldBeTrue();
        }

        return server;
    }

    private async Task GrantAsync(Actor friend, ServerSummary server, ServerPermissions permissions)
    {
        await using var scope = _services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(_owner, friend.UserId!.Value, server.Id, permissions, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task<Result<TurnedAwayPlayers>> LoadAsync(Actor actor, ServerSummary server)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ServerPlayers>().LoadAsync(actor, server.Id, Cancellation);
    }

    private async Task<Result> LetInAsync(Actor actor, ServerSummary server, string player)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ServerPlayers>().LetInAsync(actor, server.Id, player, Cancellation);
    }

    private async Task<ActivityEntry> LatestActivityAsync() =>
        (await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation))[0];
}

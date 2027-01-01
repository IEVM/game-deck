using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Backups;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Backups;

/// <summary>
/// Minecraft, whose manifest says it saves over RCON, with its world of 2 MiB in
/// minecraft/data/world and its RCON settings in minecraft/data/server.properties, backed up
/// to a folder of the backups folder. It takes an hour to stop, on a clock that only moves
/// when a test moves it, so a backup that stopped it would not end.
/// </summary>
public sealed class ServerBackupSaveTests : IAsyncLifetime
{
    private const string Password = "the backup password the owner kept";
    private const string RconPassword = "a password the image made";
    private const string Settings = "minecraft/data/server.properties";

    private const string Minecraft = """
        schema: 3
        id: minecraft
        name: Minecraft
        world:
          folder: world
          marker: level.dat
        backup:
          save: minecraft
          rcon:
            settings: server.properties
            enabled: enable-rcon
            port: rcon.port
            password: rcon.password
        """;

    private static FolderBackupLocation Ssd { get; } = new("gamedeck");

    private readonly TestSecretKey _key = new();
    private TestServices _services = null!;
    private Actor _owner = null!;
    private ServerOperations _operations = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedGameFiles Files => _services.Provider.GetRequiredService<SimulatedGameFiles>();

    private SimulatedRcon Rcon => _services.Provider.GetRequiredService<SimulatedRcon>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync(_key.AddTo);
        _owner = await _services.CreateOwnerAsync();
        _operations = _services.Provider.GetRequiredService<ServerOperations>();
        await _services.UseCatalogAsync([new CatalogFile("minecraft.yaml", Minecraft)]);
        await _services.StartContainerMonitorAsync();
        Files.AddFile("minecraft/data/world/level.dat", 2 * 1024 * 1024);
        Files.AddFile(Settings, $"""
            #Minecraft server properties
            enable-rcon=true
            rcon.port=25575
            rcon.password={RconPassword}
            """);
        await using var scope = _services.CreateScope();
        var added = await scope.ServiceProvider.GetRequiredService<BackupDestinations>().AddAsync(_owner, "Second SSD", Ssd, Password, Cancellation);
        added.Succeeded.ShouldBeTrue(added.Error?.Message);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public async Task Runs_on_while_its_world_is_backed_up_once_the_game_has_saved()
    {
        var server = await AdoptAsync(ContainerState.Running);
        Rcon.Listen("minecraft", 25575, RconPassword);

        await BackUpAsync(server);

        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        Rcon.SentTo("minecraft", 25575).ShouldBe(["save-off", "save-all flush", "save-on"]);
        Rcon.Saves("minecraft", 25575).ShouldBeTrue();
        (await SnapshotsAsync()).ShouldHaveSingleItem().Folder.ShouldBe("minecraft/data/world");
        var logged = await LatestActivityAsync();
        (logged.Action, logged.Details).ShouldBe((ActivityAction.ServerBackedUp, "2 MiB to Second SSD, while it ran"));
    }

    [Fact]
    public async Task Reads_a_password_as_Minecraft_escapes_it()
    {
        var server = await AdoptAsync(ContainerState.Running);
        Files.AddFile(Settings, "enable-rcon = true\nrcon.port:25575\n! a comment\nrcon.password=p\\:ss\\=w\\u00f6rd\\\\\n");
        Rcon.Listen("minecraft", 25575, "p:ss=wörd\\");

        await BackUpAsync(server);

        (await LatestActivityAsync()).Details.ShouldBe("2 MiB to Second SSD, while it ran");
    }

    [Theory]
    [InlineData("enable-rcon=false\nrcon.port=25575\nrcon.password=x", "RCON is off: enable-rcon in minecraft/data/server.properties is not true.")]
    [InlineData("enable-rcon=true\nrcon.port=rcon\nrcon.password=x", "rcon.port in minecraft/data/server.properties is not a port.")]
    [InlineData("enable-rcon=true\nrcon.port=25575\nrcon.password=", "rcon.password in minecraft/data/server.properties is empty.")]
    public async Task Is_stopped_for_it_when_the_settings_do_not_let_it_save(string settings, string reason)
    {
        var server = await AdoptAsync(ContainerState.Running, stopDuration: TimeSpan.Zero);
        Files.AddFile(Settings, settings);
        Rcon.Listen("minecraft", 25575, "x");

        await BackUpAsync(server);

        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        Rcon.SentTo("minecraft", 25575).ShouldBeEmpty();
        (await LatestActivityAsync()).Details.ShouldBe($"2 MiB to Second SSD. It was stopped for it, as it could not be told to save: {reason}");
    }

    [Fact]
    public async Task Is_stopped_for_it_when_RCON_cannot_be_reached()
    {
        var server = await AdoptAsync(ContainerState.Running, stopDuration: TimeSpan.Zero);

        await BackUpAsync(server);

        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        var logged = await LatestActivityAsync();
        (logged.Action, logged.Details).ShouldBe((
            ActivityAction.ServerBackedUp,
            "2 MiB to Second SSD. It was stopped for it, as it could not be told to save: "
            + "RCON at minecraft:25575 could not be reached: there is no container of that name on the networks the panel is on."));
    }

    [Fact]
    public async Task Is_restarted_when_it_does_not_save_again()
    {
        var server = await AdoptAsync(ContainerState.Running, stopDuration: TimeSpan.Zero);
        Rcon.Listen("minecraft", 25575, RconPassword);
        Rcon.FailSaveOn("minecraft", 25575, times: 2);

        (await BackUpNowAsync(server)).Succeeded.ShouldBeTrue();

        // It asks a second time after a moment.
        await Eventually.TrueAsync(() =>
        {
            _services.Time.Advance(TimeSpan.FromSeconds(1));
            return _operations.Find(server.Id) is null;
        });
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        (await LatestActivityAsync()).Details.ShouldBe(
            "2 MiB to Second SSD, while it ran. It was restarted after, as it did not save again: "
            + "RCON at minecraft:25575 did not answer as it should: the connection was reset.");
    }

    [Fact]
    public async Task Tells_a_server_that_is_off_nothing()
    {
        var server = await AdoptAsync(ContainerState.Exited);
        Rcon.Listen("minecraft", 25575, RconPassword);

        await BackUpAsync(server);

        Rcon.SentTo("minecraft", 25575).ShouldBeEmpty();
        (await LatestActivityAsync()).Details.ShouldBe("2 MiB to Second SSD");
    }

    private async Task<ServerSummary> AdoptAsync(ContainerState state, TimeSpan? stopDuration = null)
    {
        _services.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server")
        {
            State = state,
            StopDuration = stopDuration ?? TimeSpan.FromHours(1),
        });
        await Eventually.TrueAsync(() => _services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("minecraft"));

        await using var scope = _services.CreateScope();
        var server = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, "Minecraft", "minecraft", Cancellation)).Value;
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(_owner, server.Id, "minecraft", "minecraft/data", Cancellation)).Succeeded.ShouldBeTrue();
        return server;
    }

    private async Task<Result> BackUpNowAsync(ServerSummary server)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ServerBackups>().BackUpAsync(_owner, server.Id, Cancellation);
    }

    /// <summary>Backs it up and waits until that has ended.</summary>
    private async Task BackUpAsync(ServerSummary server)
    {
        (await BackUpNowAsync(server)).Succeeded.ShouldBeTrue();
        await Eventually.TrueAsync(() => _operations.Find(server.Id) is null);
    }

    private async Task<IReadOnlyList<BackupSnapshot>> SnapshotsAsync() =>
        (await _services.Provider.GetRequiredService<SimulatedBackupStore>().ListAsync(new BackupRepository(Ssd, Password), server: null, Cancellation)).Value;

    private async Task<ContainerState> StateOfAsync() =>
        (await _services.Containers.ListAsync(Cancellation)).Single(container => container.Name == "minecraft").State;

    private async Task<ActivityEntry> LatestActivityAsync() =>
        (await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation))[0];
}

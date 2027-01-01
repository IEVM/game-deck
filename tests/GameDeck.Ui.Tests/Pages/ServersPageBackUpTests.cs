using Bunit;
using GameDeck.Core;
using GameDeck.Core.Backups;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Backups;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>Backing up a server's world from its card, to a folder of the backups folder.</summary>
public sealed partial class ServersPageTests
{
    private static FolderBackupLocation BackupFolder { get; } = new("gamedeck");

    private SimulatedBackupStore BackupStore => Panel.Provider.GetRequiredService<SimulatedBackupStore>();

    [Fact]
    public async Task The_owner_backs_up_a_world_after_saying_the_server_stops_for_it()
    {
        var server = await EnshroudedAsync(ContainerState.Running);
        await AddBackupDestinationAsync();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=enshrouded] [data-back-up]").Click();
        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog").TextContent.ShouldContain(
            "It stops while its world is backed up to every backup destination, and starts again after."));
        ButtonIn(dialogs.Find(".mud-dialog"), "Back up").Click();

        await Eventually.TrueAsync(() => Panel.Provider.GetRequiredService<ServerOperations>().Find(server.Id) is null);
        (await BackupsInAsync()).ShouldHaveSingleItem().Server.ShouldBe(server.Id);
        page.WaitForAssertion(() => StateOf(page, "enshrouded").ShouldBe("Running"));
    }

    [Fact]
    public async Task A_game_that_can_be_told_to_save_is_said_to_keep_running_and_does()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        await Panel.UseSampleCatalogAsync();
        await Panel.StartContainerMonitorAsync();
        GameFiles.AddFile("minecraft/data/world/level.dat", 2 * 1024 * 1024);
        GameFiles.AddFile("minecraft/data/server.properties", "enable-rcon=true\nrcon.port=25575\nrcon.password=made up\n");
        Panel.Provider.GetRequiredService<SimulatedRcon>().Listen("minecraft", 25575, "made up");
        var server = await AdoptAsync("Minecraft", "minecraft");
        await using (var scope = Panel.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(Owner, server.Id, "minecraft", "minecraft/data", Cancellation)).Succeeded.ShouldBeTrue();
        }

        await AddBackupDestinationAsync();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=minecraft] [data-back-up]").Click();
        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog").TextContent.ShouldContain(
            "It keeps running while its world is backed up to every backup destination: it is told to save first"));
        ButtonIn(dialogs.Find(".mud-dialog"), "Back up").Click();

        await Eventually.TrueAsync(() => Panel.Provider.GetRequiredService<ServerOperations>().Find(server.Id) is null);
        (await BackupsInAsync()).ShouldHaveSingleItem().Server.ShouldBe(server.Id);
        Panel.Provider.GetRequiredService<SimulatedRcon>().SentTo("minecraft", 25575).ShouldBe(["save-off", "save-all flush", "save-on"]);
        StateOf(page, "minecraft").ShouldBe("Running");
    }

    [Fact]
    public async Task A_server_that_is_off_is_said_to_stay_off_while_it_is_backed_up()
    {
        await EnshroudedAsync(ContainerState.Exited);
        await AddBackupDestinationAsync();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=enshrouded] [data-back-up]").Click();

        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog").TextContent.ShouldContain(
            "Its world is backed up to every backup destination. It stays off."));
    }

    [Fact]
    public async Task A_failed_backup_says_which_destination_failed_on_the_card_to_the_owner_only()
    {
        var server = await EnshroudedAsync(ContainerState.Running);
        await AddBackupDestinationAsync();
        BackupStore.Disconnect(BackupFolder);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=enshrouded] [data-back-up]").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Back up").Click();

        page.WaitForAssertion(() => page.Find("[data-server=enshrouded] .mud-alert").TextContent.ShouldStartWith("Backing up to Second SSD failed: "));
        page.Find("[data-server=enshrouded] .mud-alert").TextContent.ShouldEndWith("No backup was made. It was started again.");

        // A friend sees that it failed, but not where to.
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await AllowAsync(friend, server, ServerPermissions.Start);
        await SignInAsync(friend);
        var asFriend = Render<Servers>();
        asFriend.WaitForAssertion(() => asFriend.Find("[data-server=enshrouded] .mud-alert").TextContent.ShouldBe(
            "Backing up failed, so no backup was made. It was started again. The owner can see why in the activity log."));
    }

    [Fact]
    public async Task Only_who_may_stop_it_backs_up_and_only_with_a_destination()
    {
        var server = await EnshroudedAsync(ContainerState.Running);
        var page = Render<Servers>();
        page.WaitForElement("[data-server=enshrouded] [data-update]");
        page.FindAll("[data-server=enshrouded] [data-back-up]").ShouldBeEmpty();

        await AddBackupDestinationAsync();
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await AllowAsync(friend, server, ServerPermissions.All & ~ServerPermissions.StopRestart);
        await SignInAsync(friend);
        var asFriend = Render<Servers>();
        asFriend.WaitForElement("[data-server=enshrouded] [data-world-button]");
        asFriend.FindAll("[data-server=enshrouded] [data-back-up]").ShouldBeEmpty();

        await AllowAsync(friend, server, ServerPermissions.StopRestart);
        Render<Servers>().WaitForElement("[data-server=enshrouded] [data-back-up]");
    }

    private async Task AddBackupDestinationAsync()
    {
        await using var scope = Panel.CreateScope();
        var added = await scope.ServiceProvider.GetRequiredService<BackupDestinations>()
            .AddAsync(Owner, "Second SSD", BackupFolder, "the backup password the owner kept", Cancellation);
        added.Succeeded.ShouldBeTrue(added.Error?.Message);
    }

    private async Task AllowAsync(Actor friend, ServerSummary server, ServerPermissions permissions)
    {
        await using var scope = Panel.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(Owner, friend.UserId!.Value, server.Id, permissions, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task<IReadOnlyList<BackupSnapshot>> BackupsInAsync() =>
        (await BackupStore.ListAsync(new BackupRepository(BackupFolder, "the backup password the owner kept"), server: null, Cancellation)).Value;
}

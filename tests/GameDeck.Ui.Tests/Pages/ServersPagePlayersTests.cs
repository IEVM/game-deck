using Bunit;
using GameDeck.Core.Activity;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>Letting in, from a server's card, the players its whitelist turned away.</summary>
public sealed partial class ServersPageTests
{
    private const string TurnedAway = "lost connection: You are not white-listed on this server!";

    private SimulatedRcon Rcon => Panel.Provider.GetRequiredService<SimulatedRcon>();

    [Fact]
    public async Task The_owner_lets_in_a_player_the_whitelist_turned_away()
    {
        await MinecraftAsync(ContainerState.Running);
        Panel.Containers.WriteLog("minecraft", $"[12:00:00] [Server thread/INFO]: anna (/10.0.0.7:50273) {TurnedAway}");
        Panel.Containers.WriteLog("minecraft", $"[12:00:05] [Server thread/INFO]: anna (/10.0.0.7:50280) {TurnedAway}");
        Panel.Containers.WriteLog("minecraft", $"[12:00:09] [Server thread/INFO]: ben (/10.0.0.8:50290) {TurnedAway}");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=minecraft] [data-players]").Click();
        dialogs.WaitForElement("tr[data-player=anna]").TextContent.ShouldContain("Tried 2 times");
        ButtonIn(dialogs.Find("tr[data-player=anna]"), "Let in").Click();

        dialogs.WaitForAssertion(() => dialogs.Find("[data-let-in]").TextContent.ShouldBe("anna can join Minecraft now."));
        dialogs.FindAll("tr[data-player]").Select(row => row.GetAttribute("data-player")).ShouldBe(["ben"]);
        Rcon.SentTo("minecraft", 25575).ShouldBe(["whitelist add anna"]);
        var logged = (await Panel.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(1, Cancellation))[0];
        (logged.Action, logged.Details).ShouldBe((ActivityAction.PlayerLetIn, "anna"));
    }

    [Fact]
    public async Task A_server_that_is_off_lists_them_but_lets_no_one_in()
    {
        await MinecraftAsync(ContainerState.Running);
        Panel.Containers.WriteLog("minecraft", $"[12:00:00] [Server thread/INFO]: anna (/10.0.0.7:50273) {TurnedAway}");
        await Panel.Containers.StopAsync("minecraft", Cancellation);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();
        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Stopped"));

        page.Find("[data-server=minecraft] [data-players]").Click();

        ButtonIn(dialogs.WaitForElement("tr[data-player=anna]"), "Let in").HasAttribute("disabled").ShouldBeTrue();
        dialogs.Find("[data-hint]").TextContent.ShouldContain("Start Minecraft to let players in");
    }

    [Fact]
    public async Task Says_when_no_one_was_turned_away_and_why_a_player_was_not_let_in()
    {
        await MinecraftAsync(ContainerState.Running);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=minecraft] [data-players]").Click();
        dialogs.WaitForElement("[data-no-players]");

        Rcon.NoSuchPlayer("minecraft", 25575, "ghost");
        Panel.Containers.WriteLog("minecraft", $"[12:00:00] [Server thread/INFO]: ghost (/10.0.0.9:50300) {TurnedAway}");
        dialogs.Find(".mud-dialog-actions button").Click();
        page.Find("[data-server=minecraft] [data-players]").Click();
        ButtonIn(dialogs.WaitForElement("tr[data-player=ghost]"), "Let in").Click();

        dialogs.WaitForAssertion(() => dialogs.Find("[data-error]").TextContent.ShouldBe(
            ServerPlayerErrors.Refused("Minecraft", "ghost", "That player does not exist").Message));
    }

    [Fact]
    public async Task Only_who_may_let_players_in_sees_them_and_only_for_a_game_with_a_whitelist()
    {
        // Valheim runs no game from the catalog, so the panel knows no whitelist of it.
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server") { State = ContainerState.Running });
        var server = await MinecraftAsync(ContainerState.Running);
        await AdoptAsync("Valheim", "valheim");
        var page = Render<Servers>();
        page.WaitForElement("[data-server=minecraft] [data-players]");
        page.WaitForElement("[data-server=valheim]");
        page.FindAll("[data-server=valheim] [data-players]").ShouldBeEmpty();

        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await AllowAsync(friend, server, ServerPermissions.All & ~ServerPermissions.Players);
        await SignInAsync(friend);
        var asFriend = Render<Servers>();
        asFriend.WaitForElement("[data-server=minecraft] [data-world-button]");
        asFriend.FindAll("[data-server=minecraft] [data-players]").ShouldBeEmpty();

        await AllowAsync(friend, server, ServerPermissions.Players);
        Render<Servers>().WaitForElement("[data-server=minecraft] [data-players]");
    }

    // Minecraft from the sample catalog, with RCON on and its whitelist.json in its data folder.
    private async Task<ServerSummary> MinecraftAsync(ContainerState state)
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = state });
        await Panel.UseSampleCatalogAsync();
        await Panel.StartContainerMonitorAsync();
        GameFiles.AddFile("minecraft/data/world/level.dat", 1024);
        GameFiles.AddFile("minecraft/data/server.properties", "enable-rcon=true\nrcon.port=25575\nrcon.password=made up\n");
        Rcon.Listen("minecraft", 25575, "made up", "minecraft/data/whitelist.json");
        var server = await AdoptAsync("Minecraft", "minecraft");
        await using var scope = Panel.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(Owner, server.Id, "minecraft", "minecraft/data", Cancellation)).Succeeded.ShouldBeTrue();
        return server;
    }
}

using Bunit;
using GameDeck.Core.Catalog;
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

/// <summary>Updating a server's game from its card, with Enshrouded's update steps.</summary>
public sealed partial class ServersPageTests
{
    private const string EnshroudedWithUpdate = """
        schema: 2
        id: enshrouded
        name: Enshrouded
        description: The dedicated server.
        world:
          folder: savegame
          marker: "*.ksd"
        update:
          - stop
          - delete: steamapps/appmanifest_*.acf
          - start
          - wait-for-log: Server is ready
        """;

    // A game whose manifest does not say how to update it.
    private const string ValheimWithoutUpdate = """
        schema: 1
        id: valheim
        name: Valheim
        description: The dedicated server.
        world:
          folder: worlds_local
          marker: "*.db"
        """;

    private SimulatedGameFiles UpdateFiles => Panel.Provider.GetRequiredService<SimulatedGameFiles>();

    [Fact]
    public async Task The_owner_updates_a_game_after_saying_what_the_update_does()
    {
        var server = await EnshroudedAsync(ContainerState.Running);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=enshrouded] [data-update]").Click();
        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog").TextContent.ShouldContain(
            "The panel will stop it, keep an undo point of enshrouded/data/savegame, delete steamapps/appmanifest_*.acf, start it again and wait until the log says \u201cServer is ready\u201d. "
            + "There is no backup destination, so it is not backed up first."));
        ButtonIn(dialogs.Find(".mud-dialog"), "Cancel").Click();
        UpdateFiles.Files().ShouldContain("enshrouded/data/steamapps/appmanifest_2278520.acf");

        page.Find("[data-server=enshrouded] [data-update]").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Update").Click();

        await Eventually.TrueAsync(() => Panel.Provider.GetRequiredService<ServerOperations>().Find(server.Id) is null);
        UpdateFiles.Files().ShouldNotContain("enshrouded/data/steamapps/appmanifest_2278520.acf");
        UpdateFiles.Files().ShouldContain(file => file.StartsWith("enshrouded/data/savegame.backup-", StringComparison.Ordinal));
        page.WaitForAssertion(() => StateOf(page, "enshrouded").ShouldBe("Running"));
    }

    [Fact]
    public async Task A_failed_update_says_where_it_stopped_on_the_card()
    {
        await EnshroudedAsync(ContainerState.Running);
        UpdateFiles.RefuseChangesTo("enshrouded/data/steamapps");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=enshrouded] [data-update]").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Update").Click();

        page.WaitForAssertion(() => page.Find("[data-server=enshrouded] .mud-alert").TextContent.ShouldStartWith("Step 2, delete steamapps/appmanifest_*.acf, failed: "));
        page.Find("[data-server=enshrouded] .mud-alert").TextContent.ShouldContain("It was started again.");
    }

    [Fact]
    public async Task Only_who_may_stop_it_updates_a_game_that_says_how()
    {
        var server = await EnshroudedAsync(ContainerState.Exited);
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server") { State = ContainerState.Running });
        UpdateFiles.AddFolder("valheim/data/worlds_local");
        var valheim = await AdoptAsync("Valheim", "valheim");
        await using (var scope = Panel.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(Owner, valheim.Id, "valheim", "valheim/data", Cancellation)).Succeeded.ShouldBeTrue();
        }

        var page = Render<Servers>();
        page.WaitForElement("[data-server=enshrouded] [data-update]");
        page.WaitForAssertion(() => page.Find("[data-server=valheim] [data-world]").TextContent.ShouldContain("Valheim"));
        page.FindAll("[data-server=valheim] [data-update]").ShouldBeEmpty();

        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await using (var scope = Panel.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(Owner, friend.UserId!.Value, server.Id, ServerPermissions.Start, Cancellation)).Succeeded.ShouldBeTrue();
        }

        await SignInAsync(friend);
        var asFriend = Render<Servers>();
        asFriend.WaitForAssertion(() => ButtonsIn(asFriend.Find("[data-server=enshrouded]")).ShouldBe(["Start"]));
    }

    [Fact]
    public async Task A_server_that_is_off_is_said_to_stay_off()
    {
        await EnshroudedAsync(ContainerState.Exited);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=enshrouded] [data-update]").Click();

        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog").TextContent.ShouldContain(
            "It stays off. The panel will keep an undo point of enshrouded/data/savegame and delete steamapps/appmanifest_*.acf."));
    }

    private async Task<ServerSummary> EnshroudedAsync(ContainerState state)
    {
        Panel.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server")
        {
            State = state,
            StartLog = ["[Session] Server is ready, waiting for players"],
        });
        await Panel.UseCatalogAsync([new CatalogFile("enshrouded.yaml", EnshroudedWithUpdate), new CatalogFile("valheim.yaml", ValheimWithoutUpdate)]);
        await Panel.StartContainerMonitorAsync();
        UpdateFiles.AddFile("enshrouded/data/savegame/3ad85aea.ksd", 1000);
        UpdateFiles.AddFile("enshrouded/data/steamapps/appmanifest_2278520.acf", 10);
        var server = await AdoptAsync("Enshrouded", "enshrouded");
        await using var scope = Panel.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(Owner, server.Id, "enshrouded", "enshrouded/data", Cancellation)).Succeeded.ShouldBeTrue();
        return server;
    }
}

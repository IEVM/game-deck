using Bunit;
using GameDeck.Core.GameData;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>Each server's game and data folder on the Servers page, with the sample catalog.</summary>
public sealed partial class ServersPageTests
{
    private SimulatedGameFiles GameFiles => Panel.Provider.GetRequiredService<SimulatedGameFiles>();

    [Fact]
    public async Task The_owner_sets_a_servers_game_and_data_folder_and_the_card_says_what_is_there()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        await Panel.UseSampleCatalogAsync();
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        GameFiles.AddFolder("minecraft/data/world");
        GameFiles.AddFolder("enshrouded");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.WaitForElement("[data-server=minecraft]"), "Edit").Click();
        dialogs.WaitForElement("input[data-field=folder]").Input("minecraft/world");
        dialogs.FindAll("datalist option").Select(option => option.GetAttribute("value"))
            .ShouldBe(["enshrouded", "minecraft", "minecraft/data"]);
        var game = dialogs.FindComponent<MudSelect<string>>();
        await dialogs.InvokeAsync(() => game.Instance.ValueChanged.InvokeAsync("minecraft"));
        dialogs.Find("form").Submit();

        // Refused, and still open with what was chosen.
        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog .mud-alert").TextContent.ShouldContain(GameDataErrors.FolderMissing("minecraft/world").Message));
        dialogs.Find("input[data-field=folder]").Input("minecraft/data");
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => page.Find("[data-server=minecraft] [data-world]").TextContent.ShouldBe("Minecraft · no level.dat in minecraft/data/world, so no world there"));
        page.Find("[data-server=minecraft] [data-world]").ClassList.ShouldContain("mud-warning-text");
        dialogs.FindAll(".mud-dialog").ShouldBeEmpty();

        GameFiles.AddFile("minecraft/data/world/level.dat");
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await SignInAsync(friend);
        var asFriend = Render<Servers>();
        asFriend.WaitForAssertion(() => asFriend.Find("[data-server=minecraft] [data-world]").TextContent.ShouldBe("Minecraft · world in minecraft/data/world"));
        asFriend.Find("[data-server=minecraft] [data-world]").ClassList.ShouldNotContain("mud-warning-text");
    }

    [Fact]
    public async Task Without_a_game_data_folder_the_owner_sets_only_the_game()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        await Panel.UseSampleCatalogAsync();
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        GameFiles.IsAvailable = false;
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.WaitForElement("[data-server=minecraft]"), "Edit").Click();
        var folder = dialogs.WaitForElement("input[data-field=folder]");
        folder.HasAttribute("disabled").ShouldBeTrue();
        dialogs.Find(".mud-dialog").TextContent.ShouldContain("The panel has no game data folder yet; the deployment guide says how to give it one.");
        var game = dialogs.FindComponent<MudSelect<string>>();
        await dialogs.InvokeAsync(() => game.Instance.ValueChanged.InvokeAsync("enshrouded"));
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => page.Find("[data-server=minecraft] [data-world]").TextContent.ShouldBe("Enshrouded · no data folder set"));
    }

    [Fact]
    public async Task A_new_servers_game_is_one_of_the_catalog_or_none()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        await Panel.UseSampleCatalogAsync();
        await Panel.StartContainerMonitorAsync();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.WaitForElement("tr:has([data-container=minecraft])"), "Add as server").Click();

        dialogs.WaitForElement("input[data-field=folder]");
        dialogs.FindComponents<MudSelectItem<string>>().Select(item => item.Instance.Value).ShouldBe(["", "enshrouded", "minecraft"]);
    }
}

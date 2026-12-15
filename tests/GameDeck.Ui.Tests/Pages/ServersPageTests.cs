using AngleSharp.Dom;
using Bunit;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

public sealed class ServersPageTests : PageTests
{
    [Fact]
    public async Task Shows_every_server_with_what_it_is_doing()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        await AdoptAsync("Valheim", "valheim");
        await AdoptAsync("Terraria", "terraria");

        var page = Render<Servers>();

        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Running"));
        StateOf(page, "valheim").ShouldBe("Stopped");
        StateOf(page, "terraria").ShouldBe("Container missing");
        page.Find("[data-server=minecraft] h2").TextContent.ShouldBe("Minecraft");
        page.FindAll(".mud-alert").ShouldBeEmpty();
    }

    [Fact]
    public async Task Follows_the_servers_as_they_change()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        var page = Render<Servers>();
        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Running"));

        await Panel.Containers.StopAsync("minecraft", Cancellation);

        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Stopped"));
    }

    [Fact]
    public async Task Says_so_when_Docker_cannot_be_reached()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("jellyfin", "jellyfin/jellyfin") { State = ContainerState.Running });
        var monitor = await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        var page = Render<Servers>();
        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Running"));
        page.FindAll("[data-container]").ShouldHaveSingleItem();

        Panel.Containers.BreakConnection();

        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Unknown"));
        page.Find(".mud-alert").TextContent.ShouldContain("cannot reach Docker");
        // Nothing is known about the other containers either, not even that there are none.
        page.Markup.ShouldNotContain("Other containers on this host");
        monitor.IsAvailable.ShouldBeFalse();
    }

    [Fact]
    public async Task Says_when_there_are_no_servers_yet()
    {
        Panel.Containers.Add(new SimulatedContainer("jellyfin", "jellyfin/jellyfin") { State = ContainerState.Running });
        await Panel.StartContainerMonitorAsync();

        var page = Render<Servers>();

        page.WaitForAssertion(() => page.Find(".gd-empty").TextContent.ShouldContain("No servers yet"));
        page.FindAll("[data-server]").ShouldBeEmpty();
    }

    [Fact]
    public async Task The_owner_adds_a_container_as_a_server()
    {
        Panel.Containers.Add(new SimulatedContainer("jellyfin", "jellyfin/jellyfin") { State = ContainerState.Running });
        await Panel.StartContainerMonitorAsync();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.Find("tr:has([data-container=jellyfin])"), "Add as server").Click();
        dialogs.WaitForAssertion(() => dialogs.Find("input").GetAttribute("value").ShouldBe("jellyfin"));
        dialogs.Find("input").Input("Jellyfin");
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => page.Find("[data-server=jellyfin] h2").TextContent.ShouldBe("Jellyfin"));
        StateOf(page, "jellyfin").ShouldBe("Running");
        page.FindAll("[data-container]").ShouldBeEmpty();
        dialogs.FindAll(".mud-dialog").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_refused_name_keeps_the_dialog_open_and_says_why()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.Find("tr:has([data-container=valheim])"), "Add as server").Click();
        dialogs.WaitForElement("input").Input("minecraft");
        dialogs.Find("form").Submit();

        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog").TextContent.ShouldContain(ServerErrors.NameTaken.Message));
        dialogs.Find("input").GetAttribute("value").ShouldBe("minecraft");
        page.FindAll("[data-server]").ShouldHaveSingleItem();
    }

    [Fact]
    public async Task The_owner_renames_a_server()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.Find("[data-server=minecraft]"), "Rename").Click();
        dialogs.WaitForElement("input").Input("Minecraft Creative");
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => page.Find("[data-server=minecraft] h2").TextContent.ShouldBe("Minecraft Creative"));
    }

    [Fact]
    public async Task The_owner_removes_a_server_after_confirming_and_its_container_stays()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.Find("[data-server=minecraft]"), "Remove").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Cancel").Click();
        page.FindAll("[data-server]").ShouldHaveSingleItem();

        ButtonIn(page.Find("[data-server=minecraft]"), "Remove").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Remove").Click();

        page.WaitForAssertion(() => page.FindAll("[data-server]").ShouldBeEmpty());
        page.Find("[data-container=minecraft]").ShouldNotBeNull();
        (await Panel.Containers.ListAsync(Cancellation)).ShouldHaveSingleItem().State.ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task A_change_that_fails_says_why()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        await Panel.StartContainerMonitorAsync();
        var server = await AdoptAsync("Minecraft", "minecraft");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        // Removed elsewhere, such as in another tab, after this page loaded.
        await using (var scope = Panel.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ServerManagement>().RemoveAsync(Owner, server.Id, Cancellation);
        }

        ButtonIn(page.Find("[data-server=minecraft]"), "Remove").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Remove").Click();

        page.WaitForAssertion(() => page.Find(".mud-alert").TextContent.ShouldContain(ServerErrors.NotFound.Message));
        page.FindAll("[data-server]").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_friend_sees_the_servers_but_cannot_change_them()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("jellyfin", "jellyfin/jellyfin") { State = ContainerState.Running });
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await SignInAsync(friend);

        var page = Render<Servers>();

        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Running"));
        page.FindAll("button").ShouldBeEmpty();
        page.FindAll("[data-container]").ShouldBeEmpty();
    }

    private static IElement ButtonIn(IElement scope, string text) =>
        scope.QuerySelectorAll("button").Single(button => button.TextContent.Trim() == text);

    private async Task<ServerSummary> AdoptAsync(string name, string containerName)
    {
        await using var scope = Panel.CreateScope();
        var adopted = await scope.ServiceProvider.GetRequiredService<ServerManagement>()
            .AdoptAsync(Owner, name, containerName, Cancellation);
        adopted.Succeeded.ShouldBeTrue();
        return adopted.Value;
    }

    private static string StateOf(IRenderedComponent<Servers> page, string containerName) =>
        page.Find($"[data-server={containerName}] .mud-chip").TextContent.Trim();
}

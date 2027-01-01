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

public sealed partial class ServersPageTests : PageTests
{
    [Fact]
    public async Task Shows_every_server_with_what_it_is_doing()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        var minecraft = await AdoptAsync("Minecraft", "minecraft");
        await AdoptAsync("Valheim", "valheim");
        await AdoptAsync("Terraria", "terraria");

        var page = Render<Servers>();

        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Running"));
        StateOf(page, "valheim").ShouldBe("Stopped");
        StateOf(page, "terraria").ShouldBe("Container missing");
        page.Find("[data-server=minecraft] h2").TextContent.ShouldBe("Minecraft");
        page.Find("[data-server=minecraft] a").GetAttribute("href").ShouldBe($"servers/{minecraft.Id}/logs");
        page.Find("[data-server=valheim] a").TextContent.Trim().ShouldBe("Logs");
        page.FindAll("[data-server=terraria] a").ShouldBeEmpty();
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
    public async Task GameDecks_own_containers_are_not_offered()
    {
        Panel.Containers.Add(new SimulatedContainer("jellyfin", "jellyfin/jellyfin") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("gamedeck-panel-1", "ghcr.io/ievm/game-deck") { State = ContainerState.Running, IsPartOfGameDeck = true });
        await Panel.StartContainerMonitorAsync();

        var page = Render<Servers>();

        page.WaitForAssertion(() => page.Find("[data-container]").GetAttribute("data-container").ShouldBe("jellyfin"));
        page.FindAll("[data-container]").ShouldHaveSingleItem();
        page.Markup.ShouldContain("GameDeck's own containers are not listed.");
    }

    [Fact]
    public async Task A_server_on_one_of_GameDecks_own_containers_offers_only_removing_it()
    {
        // Added before GameDeck marked its own containers.
        await AdoptAsync("Proxy", "gamedeck-docker-proxy-1");
        Panel.Containers.Add(new SimulatedContainer("gamedeck-docker-proxy-1", "wollomatic/socket-proxy") { State = ContainerState.Running, IsPartOfGameDeck = true });
        await Panel.StartContainerMonitorAsync();

        var page = Render<Servers>();

        page.WaitForAssertion(() => StateOf(page, "gamedeck-docker-proxy-1").ShouldBe("Running"));
        page.Find("[data-server=gamedeck-docker-proxy-1] [data-own]").TextContent.ShouldContain("Remove it from the servers.");
        ButtonsIn(page.Find("[data-server=gamedeck-docker-proxy-1]")).ShouldBe(["Edit", "Remove"]);
        page.FindAll("[data-server=gamedeck-docker-proxy-1] a").ShouldBeEmpty();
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
        // Only the choice of what the usage charts show, which changes nothing.
        page.FindAll("button").ShouldNotBeEmpty();
        page.FindAll("button").ShouldAllBe(button => button.Closest("[data-spans], [data-measures]") != null);
        page.FindAll("[data-server] a").ShouldBeEmpty();
        page.FindAll("[data-container]").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_friend_sees_only_what_they_may_do()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        var minecraft = await AdoptAsync("Minecraft", "minecraft");
        await AdoptAsync("Valheim", "valheim");
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await using (var scope = Panel.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ServerAccess>()
                .SetAsync(Owner, friend.UserId!.Value, minecraft.Id, ServerPermissions.StopRestart | ServerPermissions.Logs, Cancellation);
        }

        // Added after anna joined, so she may not start it.
        Panel.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server"));
        await AdoptAsync("Enshrouded", "enshrouded");

        await SignInAsync(friend);
        var page = Render<Servers>();

        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Running"));
        ButtonsIn(page.Find("[data-server=minecraft]")).ShouldBe(["Restart", "Stop"]);
        page.Find("[data-server=minecraft] a").TextContent.Trim().ShouldBe("Logs");
        ButtonsIn(page.Find("[data-server=valheim]")).ShouldBe(["Start"]);
        page.FindAll("[data-server=valheim] a").ShouldBeEmpty();
        page.WaitForAssertion(() => StateOf(page, "enshrouded").ShouldBe("Stopped"));
        ButtonsIn(page.Find("[data-server=enshrouded]")).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_owner_starts_a_stopped_server()
    {
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Valheim", "valheim");
        var page = Render<Servers>();
        page.WaitForAssertion(() => StateOf(page, "valheim").ShouldBe("Stopped"));
        ButtonsIn(page.Find("[data-server=valheim]")).ShouldBe(["Start", "Schedule…", "Edit", "Remove"]);

        ButtonIn(page.Find("[data-server=valheim]"), "Start").Click();

        page.WaitForAssertion(() => StateOf(page, "valheim").ShouldBe("Running"));
        ButtonsIn(page.Find("[data-server=valheim]")).ShouldBe(["Restart", "Stop", "Schedule…", "Edit", "Remove"]);
    }

    [Fact]
    public async Task A_stop_asks_first_and_shows_progress_until_the_game_has_saved()
    {
        var saving = TimeSpan.FromSeconds(30);
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running, StopDuration = saving });
        await Panel.StartContainerMonitorAsync();
        var server = await AdoptAsync("Minecraft", "minecraft");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.Find("[data-server=minecraft]"), "Stop").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Cancel").Click();
        page.Services.GetRequiredService<ServerOperations>().Find(server.Id).ShouldBeNull();

        ButtonIn(page.Find("[data-server=minecraft]"), "Stop").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Stop").Click();

        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Stopping…"));
        page.Find("[data-server=minecraft] [role=progressbar]").GetAttribute("aria-label").ShouldBe("Stopping Minecraft");
        ButtonsIn(page.Find("[data-server=minecraft]")).ShouldBe(["Schedule…", "Edit", "Remove"]);

        await SaveAndFinishAsync(server, saving);

        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Stopped"));
        page.FindAll("[data-server=minecraft] [role=progressbar]").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_restart_asks_first()
    {
        var saving = TimeSpan.FromSeconds(30);
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running, StopDuration = saving });
        await Panel.StartContainerMonitorAsync();
        var server = await AdoptAsync("Minecraft", "minecraft");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.Find("[data-server=minecraft]"), "Restart").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Restart").Click();

        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Restarting…"));
        await SaveAndFinishAsync(server, saving);
        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Running"));
    }

    [Fact]
    public async Task A_failed_operation_says_why_on_its_server()
    {
        await Panel.StartContainerMonitorAsync();
        var server = await AdoptAsync("Terraria", "terraria");
        var page = Render<Servers>();

        // Begun elsewhere, such as in another tab; the container does not exist.
        await using (var scope = Panel.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ServerControl>().StartAsync(Owner, server.Id, Cancellation);
        }

        page.WaitForAssertion(() => page.Find("[data-server=terraria] .mud-alert").TextContent.ShouldContain(ContainerErrors.NotFound("terraria").Message));
        StateOf(page, "terraria").ShouldBe("Container missing");
    }

    [Fact]
    public async Task An_operation_that_is_refused_says_why()
    {
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        var server = await AdoptAsync("Valheim", "valheim");
        var page = Render<Servers>();
        page.WaitForAssertion(() => StateOf(page, "valheim").ShouldBe("Stopped"));

        // Removed elsewhere after this page loaded.
        await using (var scope = Panel.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ServerManagement>().RemoveAsync(Owner, server.Id, Cancellation);
        }

        ButtonIn(page.Find("[data-server=valheim]"), "Start").Click();

        page.WaitForAssertion(() => page.Find(".mud-alert").TextContent.ShouldContain(ServerErrors.NotFound.Message));
    }

    /// <summary>
    /// Moves the clock on until the stop has finished. The stop may not be waiting for the
    /// game to save yet when the clock first moves, so this keeps moving it.
    /// </summary>
    private Task SaveAndFinishAsync(ServerSummary server, TimeSpan saving)
    {
        var operations = Services.GetRequiredService<ServerOperations>();
        return Eventually.TrueAsync(() =>
        {
            Panel.Time.Advance(saving);
            return operations.Find(server.Id) is null;
        });
    }

    private static string[] ButtonsIn(IElement scope) =>
        [.. scope.QuerySelectorAll("button").Select(button => button.TextContent.Trim())];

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

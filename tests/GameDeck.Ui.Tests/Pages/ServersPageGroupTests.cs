using Bunit;
using GameDeck.Core.Capacity;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>Exclusive groups on the Servers page: of the servers in one, only one runs at a time.</summary>
public sealed partial class ServersPageTests
{
    [Fact]
    public async Task The_owner_puts_servers_in_a_group_choosing_from_those_there_are()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        Panel.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server"));
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        await GroupAsync(await AdoptAsync("Enshrouded", "enshrouded"), "Survival");
        await GroupAsync(await AdoptAsync("Minecraft", "minecraft"), "Blocks");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.Find("tr:has([data-container=valheim])"), "Add as server").Click();
        dialogs.WaitForElement("input[data-field=group]").Input("survival");
        dialogs.FindAll("datalist option").Select(option => option.GetAttribute("value")).ShouldBe(["Blocks", "Survival"]);
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => page.Find("[data-server=valheim] [data-group]").TextContent.ShouldBe("Exclusive group survival"));

        ButtonIn(page.Find("[data-server=valheim]"), "Edit").Click();
        dialogs.WaitForElement("input[data-field=group]").GetAttribute("value").ShouldBe("survival");
        dialogs.Find("input[data-field=group]").Input("");
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => page.FindAll("[data-server=valheim] [data-group]").ShouldBeEmpty());
    }

    [Fact]
    public async Task A_friend_sees_that_another_server_of_the_group_runs()
    {
        await WithSurvivalTakenAsync();
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await SignInAsync(friend);

        var page = Render<Servers>();

        page.WaitForAssertion(() => page.Find("[data-server=enshrouded] [data-hint]").TextContent.Trim()
            .ShouldBe("Only one of Survival runs at a time; Valheim is running."));
        ButtonIn(page.Find("[data-server=enshrouded]"), "Start").HasAttribute("disabled").ShouldBeTrue();
        page.FindAll("[data-server=valheim] [data-hint]").ShouldBeEmpty();
    }

    [Fact]
    public async Task The_owner_starts_a_server_of_a_taken_group_after_confirming()
    {
        await WithSurvivalTakenAsync();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();
        page.WaitForAssertion(() => ButtonsIn(page.Find("[data-server=enshrouded]")).ShouldBe(["Start anyway…", "Schedule…", "Edit", "Remove"]));

        ButtonIn(page.Find("[data-server=enshrouded]"), "Start anyway…").Click();
        var asked = dialogs.WaitForElement(".mud-dialog");
        asked.TextContent.ShouldContain(CapacityErrors.GroupTaken("Enshrouded", "Survival", "Valheim").Message + " Started anyway, the servers of its group may clash.");
        ButtonIn(asked, "Start anyway").Click();

        page.WaitForAssertion(() => StateOf(page, "enshrouded").ShouldBe("Running"));
        StateOf(page, "valheim").ShouldBe("Running");
    }

    [Fact]
    public async Task Starting_anyway_names_both_the_group_and_the_RAM()
    {
        Panel.Containers.HostMemory = Gib(16);
        var enshrouded = await WithSurvivalTakenAsync();
        await using (var scope = Panel.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ServerCapacity>().PlanForAsync(Owner, enshrouded.Id, Gib(12), Cancellation);
        }

        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();
        page.WaitForAssertion(() => page.FindAll("[data-server=enshrouded] [data-hint]").Count.ShouldBe(2));

        ButtonIn(page.Find("[data-server=enshrouded]"), "Start anyway…").Click();

        dialogs.WaitForElement(".mud-dialog").TextContent.ShouldContain(
            CapacityErrors.GroupTaken("Enshrouded", "Survival", "Valheim").Message + " "
            + CapacityErrors.Exceeded("Enshrouded", Gib(12), Gib(6)).Message
            + " Started anyway, the servers of its group may clash, and the host may run short of RAM, so games slow down or stop.");
    }

    [Fact]
    public async Task A_group_the_page_did_not_know_of_lets_the_owner_start_anyway()
    {
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server"));
        await Panel.StartContainerMonitorAsync();
        var valheim = await AdoptAsync("Valheim", "valheim");
        var enshrouded = await AdoptAsync("Enshrouded", "enshrouded");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();
        page.WaitForAssertion(() => ButtonsIn(page.Find("[data-server=enshrouded]")).ShouldBe(["Start", "Schedule…", "Edit", "Remove"]));

        // Grouped in another tab, which this page does not hear about.
        await GroupAsync(valheim, "Survival");
        await GroupAsync(enshrouded, "Survival");

        ButtonIn(page.Find("[data-server=enshrouded]"), "Start").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Start anyway").Click();

        page.WaitForAssertion(() => StateOf(page, "enshrouded").ShouldBe("Running"));
    }

    /// <summary>Valheim runs and Enshrouded is stopped, both in the group Survival.</summary>
    private async Task<ServerSummary> WithSurvivalTakenAsync()
    {
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server"));
        await Panel.StartContainerMonitorAsync();
        await GroupAsync(await AdoptAsync("Valheim", "valheim"), "Survival");
        var enshrouded = await AdoptAsync("Enshrouded", "enshrouded");
        await GroupAsync(enshrouded, "Survival");
        return enshrouded;
    }

    private async Task GroupAsync(ServerSummary server, string group)
    {
        await using var scope = Panel.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerCapacity>().SetExclusiveGroupAsync(Owner, server.Id, group, Cancellation))
            .Succeeded.ShouldBeTrue();
    }
}

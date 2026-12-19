using Bunit;
using GameDeck.Core.Combinations;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>Quick combinations on the Servers page.</summary>
public sealed partial class ServersPageTests
{
    [Fact]
    public async Task The_owner_is_offered_combinations_and_a_friend_sees_none_until_there_are_some()
    {
        await Panel.StartContainerMonitorAsync();
        var page = Render<Servers>();
        page.WaitForAssertion(() => page.Find("[data-combinations]").TextContent.ShouldContain("None yet."));
        ButtonsIn(page.Find("[data-combinations]")).ShouldBe(["Add"]);

        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await SignInAsync(friend);
        var asFriend = Render<Servers>();
        asFriend.WaitForAssertion(() => asFriend.FindAll("[data-server], .mud-paper").ShouldNotBeEmpty());
        asFriend.FindAll("[data-combinations]").ShouldBeEmpty();

        await CombineAsync("Weekend");
        var later = Render<Servers>();
        later.WaitForAssertion(() => ButtonsIn(later.Find("[data-combination=Weekend]")).ShouldBe(["Switch"]));
        later.Find("[data-combination=Weekend] [data-members]").TextContent.ShouldBe("No servers: it stops them all");
    }

    [Fact]
    public async Task The_owner_adds_edits_and_removes_combinations()
    {
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        var valheim = await AdoptAsync("Valheim", "valheim");
        var enshrouded = await AdoptAsync("Enshrouded", "enshrouded");
        await GroupAsync(valheim, "Survival");
        await GroupAsync(enshrouded, "Survival");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.WaitForElement("[data-combinations]"), "Add").Click();
        dialogs.WaitForElement("input[data-field=name]").Input("Weekend");
        dialogs.Find(".mud-dialog").TextContent.ShouldContain("Valheim · Survival");
        Tick(dialogs, "valheim");
        Tick(dialogs, "enshrouded");
        dialogs.Find("form").Submit();

        // Refused, and still open with what was chosen.
        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog .mud-alert").TextContent.ShouldContain("Enshrouded and Valheim are both in the exclusive group Survival"));
        Tick(dialogs, "enshrouded");
        Tick(dialogs, "minecraft");
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => page.Find("[data-combination=Weekend] [data-members]").TextContent.ShouldBe("Minecraft, Valheim"));
        dialogs.FindAll(".mud-dialog").ShouldBeEmpty();

        ButtonIn(page.Find("[data-combination=Weekend]"), "Edit").Click();
        dialogs.WaitForElement("input[data-field=name]").Input("Sunday");
        Tick(dialogs, "valheim");
        dialogs.Find("form").Submit();
        page.WaitForAssertion(() => page.Find("[data-combination=Sunday] [data-members]").TextContent.ShouldBe("Minecraft"));

        ButtonIn(page.Find("[data-combination=Sunday]"), "Remove").Click();
        var asked = dialogs.WaitForElement(".mud-dialog");
        asked.TextContent.ShouldContain("Its servers stay as they are, running or not.");
        ButtonIn(asked, "Remove").Click();

        page.WaitForAssertion(() => page.Find("[data-combinations]").TextContent.ShouldContain("None yet."));
    }

    [Fact]
    public async Task Switching_says_what_stops_and_starts_and_shows_how_far_it_has_got()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running, StopDuration = TimeSpan.FromSeconds(20) });
        Panel.Containers.Add(new SimulatedContainer("terraria", "ryshe/terraria") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        var minecraft = await AdoptAsync("Minecraft", "minecraft");
        await AdoptAsync("Terraria", "terraria");
        var valheim = await AdoptAsync("Valheim", "valheim");
        await CombineAsync("Weekend", valheim);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.WaitForElement("[data-combination=Weekend]"), "Switch").Click();
        var asked = dialogs.WaitForElement(".mud-dialog");
        asked.QuerySelector(".mud-dialog-title")!.TextContent.Trim().ShouldBe("Switch to Weekend?");
        asked.TextContent.ShouldContain("This stops Minecraft and Terraria, and everyone playing on them is disconnected. Then it starts Valheim.");
        ButtonIn(asked, "Switch").Click();

        // Minecraft takes a while to save, and Valheim waits for it.
        page.WaitForAssertion(() => ButtonIn(page.Find("[data-combination=Weekend]"), "Switching…").HasAttribute("disabled").ShouldBeTrue());
        StateOf(page, "valheim").ShouldBe("Stopped");

        await SaveAndFinishAsync(minecraft, TimeSpan.FromSeconds(20));

        page.WaitForAssertion(() => StateOf(page, "valheim").ShouldBe("Running"));
        page.WaitForAssertion(() => ButtonsIn(page.Find("[data-combination=Weekend]")).ShouldBe(["Switch", "Edit", "Remove"]));
        StateOf(page, "minecraft").ShouldBe("Stopped");
        StateOf(page, "terraria").ShouldBe("Stopped");

        // Now nothing would change.
        ButtonIn(page.Find("[data-combination=Weekend]"), "Switch").Click();
        page.WaitForAssertion(() => page.Find("[data-combinations] [data-notice]").TextContent.ShouldContain("What Weekend holds runs already, and nothing else does."));
        dialogs.FindAll(".mud-dialog").ShouldBeEmpty();
    }

    [Fact]
    public async Task Servers_that_do_not_fit_are_switched_to_only_by_the_owner_once_warned()
    {
        Panel.Containers.HostMemory = Gib(16);
        Panel.Containers.Add(new SimulatedContainer("palworld", "thijsvanloef/palworld-server-docker"));
        Panel.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server"));
        await Panel.StartContainerMonitorAsync();
        var palworld = await AdoptAsync("Palworld", "palworld", Gib(8));
        var enshrouded = await AdoptAsync("Enshrouded", "enshrouded");
        await CombineAsync("Big night", palworld, enshrouded);
        var tooMuch = "The servers of Big night are planned to use 12 GiB of RAM, but only 10 GiB is left for servers.";

        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await SignInAsync(friend);
        var asFriend = Render<Servers>();
        ButtonIn(asFriend.WaitForElement("[data-combination='Big night']"), "Switch").Click();
        asFriend.WaitForAssertion(() => asFriend.Find("[data-combinations] .mud-alert").TextContent.ShouldBe(tooMuch));

        await SignInAsync(Owner);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();
        ButtonIn(page.WaitForElement("[data-combination='Big night']"), "Switch").Click();
        var asked = dialogs.WaitForElement(".mud-dialog");
        asked.TextContent.ShouldContain($"This starts Enshrouded and Palworld. {tooMuch} Switched anyway, the host may run short of RAM");
        ButtonIn(asked, "Switch anyway").Click();

        page.WaitForAssertion(() => StateOf(page, "palworld").ShouldBe("Running"));
        page.WaitForAssertion(() => StateOf(page, "enshrouded").ShouldBe("Running"));
    }

    /// <summary>Ticks the server's box, or clears it if it is ticked.</summary>
    private static void Tick(IRenderedComponent<MudDialogProvider> dialogs, string containerName)
    {
        var box = dialogs.Find($"input[data-server={containerName}]");
        box.Change(!box.HasAttribute("checked"));
    }

    private async Task CombineAsync(string name, params ServerSummary[] servers)
    {
        await using var scope = Panel.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerCombinations>().AddAsync(Owner, name, [.. servers.Select(server => server.Id)], Cancellation))
            .Succeeded.ShouldBeTrue();
    }
}

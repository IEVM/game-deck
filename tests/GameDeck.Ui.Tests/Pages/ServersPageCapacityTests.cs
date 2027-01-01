using Bunit;
using GameDeck.Core;
using GameDeck.Core.Activity;
using GameDeck.Core.Capacity;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>
/// RAM capacity on the Servers page, on a host with 16 GiB, of which the default limits
/// keep 6 GiB back.
/// </summary>
public sealed partial class ServersPageTests
{
    [Fact]
    public async Task Everyone_sees_what_the_RAM_is_planned_for()
    {
        Panel.Containers.HostMemory = Gib(16);
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft", Gib(6));
        await AdoptAsync("Valheim", "valheim");
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await SignInAsync(friend);

        var page = Render<Servers>();

        page.WaitForAssertion(() => SummaryOf(page).ShouldBe("4 GiB of the host's 16 GiB left to plan for servers"));
        PartsOf(page).ShouldBe(["Host and other services, until measured 4 GiB", "Reserve 2 GiB", "Minecraft 6 GiB", "Left 4 GiB"]);
        page.Find("[data-capacity] [role=img]").GetAttribute("aria-label").ShouldBe("4 GiB of the host's 16 GiB left to plan for servers");
        page.Find("[data-plan-note]").TextContent.ShouldContain("not what it uses");
        page.FindAll("[data-capacity] button").ShouldBeEmpty();
        PlanOf(page, "minecraft").ShouldBe("Planned for 6 GiB");
        PlanOf(page, "valheim").ShouldBe("Planned for 4 GiB, the default");
    }

    [Fact]
    public async Task The_forecast_follows_servers_as_they_start_and_stop()
    {
        Panel.Containers.HostMemory = Gib(16);
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft", Gib(6));
        var page = Render<Servers>();
        page.WaitForAssertion(() => SummaryOf(page).ShouldBe("10 GiB of the host's 16 GiB left to plan for servers"));

        await Panel.Containers.StartAsync("minecraft", Cancellation);

        page.WaitForAssertion(() => PartsOf(page).ShouldContain("Minecraft 6 GiB"));
        SummaryOf(page).ShouldBe("4 GiB of the host's 16 GiB left to plan for servers");

        await Panel.Containers.StopAsync("minecraft", Cancellation);

        page.WaitForAssertion(() => PartsOf(page).ShouldNotContain("Minecraft 6 GiB"));
    }

    [Fact]
    public async Task The_owner_changes_the_RAM_kept_back_in_half_GiB_steps()
    {
        Panel.Containers.HostMemory = Gib(16);
        await Panel.StartContainerMonitorAsync();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();
        page.WaitForAssertion(() => SummaryOf(page).ShouldBe("10 GiB of the host's 16 GiB left to plan for servers"));

        ButtonIn(page.Find("[data-capacity]"), "Edit").Click();
        dialogs.WaitForElement("[data-measured]").TextContent.Trim().ShouldBe("Not measured yet: that takes an hour of readings.");
        dialogs.Find(".mud-dialog").TextContent.ShouldContain("Counts until it is measured.");
        dialogs.Find("input[data-field=baseline]").Input("2.3");

        dialogs.Find(".mud-dialog").TextContent.ShouldContain("Use steps of half a GiB, such as 3.5.");
        ButtonIn(dialogs.Find(".mud-dialog"), "Save").HasAttribute("disabled").ShouldBeTrue();

        dialogs.Find("input[data-field=baseline]").Input("2.5");
        dialogs.Find("input[data-field=reserve]").Input("0");
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => SummaryOf(page).ShouldBe("13.5 GiB of the host's 16 GiB left to plan for servers"));
        PartsOf(page).ShouldBe(["Host and other services, until measured 2.5 GiB", "Reserve 0 MiB", "Left 13.5 GiB"]);
        dialogs.FindAll(".mud-dialog").ShouldBeEmpty();
    }

    [Fact]
    public async Task Each_server_shows_the_most_RAM_it_used_next_to_its_plan()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        Panel.Containers.Add(new SimulatedContainer("palworld", "thijsvanloef/palworld-server-docker"));
        await Panel.StartContainerMonitorAsync();
        var minecraft = await AdoptAsync("Minecraft", "minecraft", Gib(6));
        var valheim = await AdoptAsync("Valheim", "valheim");
        await AdoptAsync("Palworld", "palworld");
        var now = Panel.Time.GetUtcNow();
        await Panel.Provider.GetRequiredService<IUsageHistory>().AddAsync(
        [
            ServerMinute(now.AddDays(-3), minecraft.Id, Gib(5)),
            ServerMinute(now.AddMinutes(-1), valheim.Id, MemorySize.FromMebibytes(4608)),
        ], Cancellation);
        var dialogs = Render<MudDialogProvider>();

        var page = Render<Servers>();

        page.WaitForAssertion(() => PeakOf(page, "minecraft").ShouldBe("Peaked at 5 GiB in 30 days"));
        page.Find("[data-server=minecraft] [data-peak]").ClassList.ShouldContain("gd-muted");
        PeakOf(page, "valheim").ShouldBe("Peaked at 4.5 GiB in 30 days, more than planned");
        page.Find("[data-server=valheim] [data-peak]").ClassList.ShouldContain("mud-warning-text");

        // Not run in the last 30 days.
        page.FindAll("[data-server=palworld] [data-peak]").ShouldBeEmpty();

        ButtonIn(page.Find("[data-server=valheim]"), "Edit").Click();
        dialogs.WaitForElement(".mud-dialog").TextContent
            .ShouldContain("What the game needs at most; it used up to 4.5 GiB in the last 30 days. Leave it empty for the default, 4 GiB.");
    }

    [Fact]
    public async Task The_baseline_is_measured_until_the_owner_sets_it()
    {
        Panel.Containers.HostMemory = Gib(16);
        await Panel.StartContainerMonitorAsync();
        await MeasureAsync(Gib(3));
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForAssertion(() => SummaryOf(page).ShouldBe("11 GiB of the host's 16 GiB left to plan for servers"));
        PartsOf(page).ShouldContain("Host and other services, measured 3 GiB");

        ButtonIn(page.Find("[data-capacity]"), "Edit").Click();
        var asked = dialogs.WaitForElement(".mud-dialog");
        asked.QuerySelector("[data-measured]")!.TextContent.Trim()
            .ShouldBe("Measured: 3 GiB, what they used in 99 of 100 minutes of the last 7 days.");

        // Measured, so the amount is not asked for, until the owner sets it.
        dialogs.FindAll("input[data-field=baseline]").ShouldBeEmpty();
        dialogs.Find("input[data-mode=set]").Click();
        dialogs.WaitForElement("input[data-field=baseline]").Input("5");
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => SummaryOf(page).ShouldBe("9 GiB of the host's 16 GiB left to plan for servers"));
        PartsOf(page).ShouldContain("Host and other services 5 GiB");
        (await LatestActivityAsync()).Details.ShouldBe("baseline 5 GiB, reserve 2 GiB");
    }

    [Fact]
    public async Task The_owner_edits_a_servers_name_and_RAM()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server"));
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.Find("[data-server=minecraft]"), "Edit").Click();
        dialogs.WaitForElement("input[data-field=name]").Input("Minecraft Creative");
        dialogs.Find("input[data-field=plan]").Input("6.5");
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => page.Find("[data-server=minecraft] h2").TextContent.ShouldBe("Minecraft Creative"));
        PlanOf(page, "minecraft").ShouldBe("Planned for 6.5 GiB");

        ButtonIn(page.Find("[data-server=minecraft]"), "Edit").Click();
        dialogs.WaitForElement("input[data-field=plan]").GetAttribute("value").ShouldBe("6.5");
        dialogs.Find("input[data-field=plan]").Input("");
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => PlanOf(page, "minecraft").ShouldBe("Planned for 4 GiB, the default"));
    }

    [Fact]
    public async Task The_owner_plans_the_RAM_of_a_server_while_adding_it()
    {
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        ButtonIn(page.Find("tr:has([data-container=valheim])"), "Add as server").Click();
        dialogs.WaitForElement("input[data-field=plan]").Input("8");
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => PlanOf(page, "valheim").ShouldBe("Planned for 8 GiB"));
    }

    [Fact]
    public async Task A_friend_sees_why_a_server_cannot_start()
    {
        await WithValheimNotFittingAsync();
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await SignInAsync(friend);

        var page = Render<Servers>();

        page.WaitForAssertion(() => page.Find("[data-server=valheim] [data-hint]").TextContent.Trim().ShouldBe("Needs 8 GiB of RAM; 4 GiB free."));
        ButtonIn(page.Find("[data-server=valheim]"), "Start").HasAttribute("disabled").ShouldBeTrue();
        page.FindAll("[data-server=minecraft] [data-hint]").ShouldBeEmpty();
    }

    [Fact]
    public async Task The_owner_starts_a_server_that_does_not_fit_after_confirming()
    {
        var valheim = await WithValheimNotFittingAsync();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();
        page.WaitForAssertion(() => ButtonsIn(page.Find("[data-server=valheim]")).ShouldBe(["Start anyway…", "Schedule…", "Edit", "Remove"]));

        ButtonIn(page.Find("[data-server=valheim]"), "Start anyway…").Click();
        var asked = dialogs.WaitForElement(".mud-dialog");
        asked.TextContent.ShouldContain("Valheim is planned to use 8 GiB of RAM, but only 4 GiB is free.");
        ButtonIn(asked, "Cancel").Click();
        page.Services.GetRequiredService<ServerOperations>().Find(valheim.Id).ShouldBeNull();

        ButtonIn(page.Find("[data-server=valheim]"), "Start anyway…").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Start anyway").Click();

        page.WaitForAssertion(() => StateOf(page, "valheim").ShouldBe("Running"));
        page.WaitForAssertion(() => SummaryOf(page).ShouldBe("4 GiB more planned than the host's 16 GiB"));
        (await LatestActivityAsync()).Details.ShouldBe("beyond the planned RAM: it needs 8 GiB, 4 GiB was free");
    }

    [Fact]
    public async Task A_refusal_the_page_did_not_foresee_lets_the_owner_start_anyway()
    {
        Panel.Containers.HostMemory = Gib(16);
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Valheim", "valheim", Gib(8));
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();
        page.WaitForAssertion(() => ButtonsIn(page.Find("[data-server=valheim]")).ShouldBe(["Start", "Schedule…", "Edit", "Remove"]));

        // Changed in another tab, which this page does not hear about.
        await using (var scope = Panel.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ServerCapacity>()
                .SetLimitsAsync(Owner, new CapacityLimits(BaselineMode.Set, Gib(8), Gib(2)), Cancellation);
        }

        ButtonIn(page.Find("[data-server=valheim]"), "Start").Click();
        var asked = dialogs.WaitForElement(".mud-dialog");
        asked.TextContent.ShouldContain("Valheim is planned to use 8 GiB of RAM, but only 6 GiB is free.");
        ButtonIn(asked, "Start anyway").Click();

        page.WaitForAssertion(() => StateOf(page, "valheim").ShouldBe("Running"));
        page.FindAll(".mud-alert").ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_Docker_the_forecast_says_why_it_is_unknown()
    {
        await Panel.StartContainerMonitorAsync();
        var page = Render<Servers>();
        page.WaitForAssertion(() => page.FindAll("[data-capacity] [data-summary]").ShouldHaveSingleItem());

        Panel.Containers.BreakConnection();

        page.WaitForAssertion(() => page.Find("[data-capacity]").TextContent.ShouldContain(CapacityErrors.HostUnreachable.Message));
        page.FindAll("[data-capacity] [data-summary]").ShouldBeEmpty();
        page.FindAll("[data-capacity] button").ShouldBeEmpty();
    }

    private static MemorySize Gib(decimal gibibytes) => MemorySize.FromGibibytes(gibibytes);

    /// <summary>Minecraft runs, planned for 6 GiB, leaving 4 GiB; Valheim, stopped, needs 8 GiB.</summary>
    private async Task<ServerSummary> WithValheimNotFittingAsync()
    {
        Panel.Containers.HostMemory = Gib(16);
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft", Gib(6));
        return await AdoptAsync("Valheim", "valheim", Gib(8));
    }

    private async Task<ServerSummary> AdoptAsync(string name, string containerName, MemorySize plannedMemory)
    {
        var adopted = await AdoptAsync(name, containerName);
        await using var scope = Panel.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerCapacity>().PlanForAsync(Owner, adopted.Id, plannedMemory, Cancellation))
            .Succeeded.ShouldBeTrue();
        return adopted;
    }

    private async Task<ActivityEntry> LatestActivityAsync() =>
        (await Panel.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(1, Cancellation)).Single();

    /// <summary>Keeps an hour of minutes in which everything that is not a server used that much.</summary>
    private Task MeasureAsync(MemorySize rest)
    {
        var now = Panel.Time.GetUtcNow();
        var figure = new UsageFigure(rest.Bytes, rest.Bytes, TimeSpan.FromMinutes(1));
        return Panel.Provider.GetRequiredService<IUsageHistory>().AddAsync(
            [.. Enumerable.Range(1, BaselineMeasurement.LeastMinutes).Select(minute => new UsageMinute(now.AddMinutes(-minute), null, figure, null, figure))],
            Cancellation);
    }

    private static UsageMinute ServerMinute(DateTimeOffset at, ServerId server, MemorySize peak) =>
        new(at, server, new UsageFigure(peak.Bytes / 2, peak.Bytes, TimeSpan.FromMinutes(1)), null);

    private static string PeakOf(IRenderedComponent<Servers> page, string containerName) =>
        string.Join(' ', page.Find($"[data-server={containerName}] [data-peak]").TextContent.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries));

    private static string SummaryOf(IRenderedComponent<Servers> page) =>
        page.Find("[data-capacity] [data-summary]").TextContent.Trim();

    private static string[] PartsOf(IRenderedComponent<Servers> page) =>
        [.. page.FindAll("[data-capacity] [data-part]").Select(part => string.Join(' ', part.TextContent.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries)))];

    private static string PlanOf(IRenderedComponent<Servers> page, string containerName) =>
        string.Join(' ', page.Find($"[data-server={containerName}] [data-plan]").TextContent.Split((char[])[' ', '\n'], StringSplitOptions.RemoveEmptyEntries));
}

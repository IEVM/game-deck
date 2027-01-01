using Bunit;
using GameDeck.Core.Containers;
using GameDeck.Core.Schedules;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using GameDeck.Ui.Components;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>Setting when the panel backs a server up and restarts it, from its card.</summary>
public sealed partial class ServersPageTests
{
    [Fact]
    public async Task The_owner_sets_when_a_server_is_backed_up_and_restarted()
    {
        var server = await EnshroudedAsync(ContainerState.Running);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=enshrouded] [data-schedule]").Click();
        var dialog = dialogs.WaitForElement(".mud-dialog");
        dialog.QuerySelector("[data-clock]")!.TextContent.ShouldContain($"On the host's clock: {TimeZoneInfo.Utc.DisplayName}.");
        dialogs.Find("input[data-backs-up]").Change(true);
        await dialogs.InvokeAsync(() => Interval(dialogs).ValueChanged.InvokeAsync(12));
        await dialogs.InvokeAsync(() => Hours(dialogs)[0].HourChanged.InvokeAsync(3));
        dialogs.Find("input[data-updates]").Change(true);
        await dialogs.InvokeAsync(() => Hours(dialogs)[1].HourChanged.InvokeAsync(2));
        dialogs.Find("input[data-restarts]").Change(true);
        await dialogs.InvokeAsync(() => Hours(dialogs)[2].HourChanged.InvokeAsync(6));
        dialogs.Find("[data-update-note]").TextContent.ShouldContain("world up first, and only with a backup destination.");
        dialogs.Find("[data-save]").Click();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").ShouldBeEmpty());
        (await ScheduleOfAsync(server)).ShouldBe(new ServerSchedule(BackupHour: 3, BackupEvery: 12, RestartHour: 6, UpdateHour: 2));

        // Opened again, it shows what was saved.
        page.Find("[data-server=enshrouded] [data-schedule]").Click();
        dialogs.WaitForElement("input[data-backs-up]").HasAttribute("checked").ShouldBeTrue();
        dialogs.Find("[data-backup-from]").TextContent.ShouldBe("from");
        Hours(dialogs).Select(hour => hour.Hour).ShouldBe([3, 2, 6]);
    }

    [Fact]
    public async Task Turning_both_off_keeps_no_schedule()
    {
        var server = await EnshroudedAsync(ContainerState.Running);
        await SetScheduleAsync(server, new ServerSchedule(BackupHour: 4, BackupEvery: 24, RestartHour: 5, UpdateHour: 3));
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=enshrouded] [data-schedule]").Click();
        dialogs.WaitForElement("input[data-backs-up]").Change(false);
        dialogs.Find("input[data-restarts]").Change(false);
        dialogs.Find("input[data-updates]").Change(false);
        dialogs.Find("[data-save]").Click();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").ShouldBeEmpty());
        (await ScheduleOfAsync(server)).ShouldBe(ServerSchedule.Off);
    }

    [Fact]
    public async Task A_server_whose_game_the_panel_does_not_know_is_only_restarted()
    {
        Panel.Containers.Add(new SimulatedContainer("jellyfin", "jellyfin/jellyfin") { State = ContainerState.Running });
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Jellyfin", "jellyfin");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=jellyfin] [data-schedule]").Click();

        dialogs.WaitForElement("input[data-backs-up]").HasAttribute("disabled").ShouldBeTrue();
        dialogs.Find("[data-no-world]").TextContent.ShouldContain("The panel backs up only a server whose game it knows");
        dialogs.FindAll("input[data-updates]").ShouldBeEmpty();
        dialogs.Find("input[data-restarts]").HasAttribute("disabled").ShouldBeFalse();
    }

    [Fact]
    public async Task Only_who_may_configure_a_server_sets_its_schedule()
    {
        var server = await EnshroudedAsync(ContainerState.Running);
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await AllowAsync(friend, server, ServerPermissions.All & ~ServerPermissions.Configure);
        await SignInAsync(friend);
        var asFriend = Render<Servers>();
        asFriend.WaitForElement("[data-server=enshrouded] [data-world-button]");
        asFriend.FindAll("[data-server=enshrouded] [data-schedule]").ShouldBeEmpty();

        await AllowAsync(friend, server, ServerPermissions.Configure);
        Render<Servers>().WaitForElement("[data-server=enshrouded] [data-schedule]");
    }

    private static MudSelect<int> Interval(IRenderedComponent<MudDialogProvider> dialogs) =>
        dialogs.FindComponents<MudSelect<int>>().Select(select => select.Instance).Single(select => select.UserAttributes.ContainsKey("data-backup-every"));

    /// <summary>The backup's hour, then the update's if the game has one, then the restart's.</summary>
    private static HourSelect[] Hours(IRenderedComponent<MudDialogProvider> dialogs) =>
        [.. dialogs.FindComponents<HourSelect>().Select(hour => hour.Instance)];

    private async Task SetScheduleAsync(ServerSummary server, ServerSchedule schedule)
    {
        await using var scope = Panel.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerSchedules>().SetAsync(Owner, server.Id, schedule, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private Task<ServerSchedule> ScheduleOfAsync(ServerSummary server) =>
        Panel.Provider.GetRequiredService<IServerScheduleStore>().FindAsync(server.Id, Cancellation);
}

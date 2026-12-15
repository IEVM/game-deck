using Bunit;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Ui.Tests.Pages;

public sealed class LogsPageTests : PageTests
{
    [Fact]
    public async Task Shows_the_recent_lines_and_then_new_ones()
    {
        var server = await AdoptRunningAsync("Minecraft", "minecraft");
        Panel.Containers.WriteLog("minecraft", "Loading world");
        Panel.Containers.WriteLog("minecraft", "Done! For help, type \"help\"");

        var page = Render<Logs>(parameters => parameters.Add(logs => logs.Id, server.Id.Value));

        page.WaitForAssertion(() => LinesOf(page).ShouldBe(["Loading world", "Done! For help, type \"help\""]));
        page.Find("h1").TextContent.ShouldContain("Minecraft");

        Panel.Containers.WriteLog("minecraft", "anna joined the game");

        page.WaitForAssertion(() => LinesOf(page)[^1].ShouldBe("anna joined the game"));
    }

    [Fact]
    public async Task Says_when_the_server_stops_and_goes_on_when_it_starts_again()
    {
        var server = await AdoptRunningAsync("Minecraft", "minecraft");
        Panel.Containers.WriteLog("minecraft", "Saving the world");
        var page = Render<Logs>(parameters => parameters.Add(logs => logs.Id, server.Id.Value));
        page.WaitForAssertion(() => LinesOf(page).ShouldBe(["Saving the world"]));

        await Panel.Containers.StopAsync("minecraft", Cancellation);

        page.WaitForAssertion(() => page.Find(".mud-alert").TextContent.ShouldContain("not running"));

        await Panel.Containers.StartAsync("minecraft", Cancellation);
        page.WaitForAssertion(() => page.FindAll(".mud-alert").ShouldBeEmpty());
        Panel.Containers.WriteLog("minecraft", "Loading world");

        page.WaitForAssertion(() => LinesOf(page).ShouldBe(["Saving the world", "Loading world"]));
    }

    [Fact]
    public async Task Says_when_Docker_cannot_be_reached_and_goes_on_once_it_can()
    {
        var server = await AdoptRunningAsync("Minecraft", "minecraft");
        Panel.Containers.WriteLog("minecraft", "Loading world");
        var page = Render<Logs>(parameters => parameters.Add(logs => logs.Id, server.Id.Value));
        page.WaitForAssertion(() => LinesOf(page).ShouldBe(["Loading world"]));

        Panel.Containers.BreakConnection();

        page.WaitForAssertion(() => page.Find(".mud-alert").TextContent.ShouldContain("cannot reach Docker"));

        // The page can notice before the monitor does. Restored before the monitor notices,
        // it would notice afterwards and wait to reconnect with nobody moving the clock.
        var monitor = Panel.Provider.GetRequiredService<ContainerMonitor>();
        await Eventually.TrueAsync(() => !monitor.IsAvailable);
        Panel.Containers.RestoreConnection();
        await Eventually.TrueAsync(() =>
        {
            Panel.Time.Advance(ContainerMonitor.ReconnectDelay);
            return monitor.IsAvailable;
        });
        page.WaitForAssertion(() => page.FindAll(".mud-alert").ShouldBeEmpty());
        Panel.Containers.WriteLog("minecraft", "anna joined the game");

        page.WaitForAssertion(() => LinesOf(page).ShouldBe(["Loading world", "anna joined the game"]));
    }

    [Fact]
    public async Task Keeps_only_the_latest_lines()
    {
        var server = await AdoptRunningAsync("Minecraft", "minecraft");
        var page = Render<Logs>(parameters => parameters.Add(logs => logs.Id, server.Id.Value));
        page.WaitForElement(".gd-log");

        for (var number = 1; number <= Logs.KeptLines + 100; number++)
        {
            Panel.Containers.WriteLog("minecraft", $"line {number}");
        }

        page.WaitForAssertion(() => LinesOf(page)[^1].ShouldBe($"line {Logs.KeptLines + 100}"));
        LinesOf(page).Length.ShouldBe(Logs.KeptLines);
        LinesOf(page)[0].ShouldBe("line 101");
    }

    [Fact]
    public async Task Says_why_when_the_log_cannot_be_read()
    {
        var server = await AdoptRunningAsync("Minecraft", "minecraft");
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await SignInAsync(friend);

        var page = Render<Logs>(parameters => parameters.Add(logs => logs.Id, server.Id.Value));

        page.WaitForAssertion(() => page.Find(".mud-alert").TextContent.ShouldBe(ServerErrors.NotAllowed("Minecraft", ServerPermissions.Logs).Message));
        page.FindAll(".gd-log").ShouldBeEmpty();
    }

    private async Task<ServerSummary> AdoptRunningAsync(string name, string containerName)
    {
        Panel.Containers.Add(new SimulatedContainer(containerName, "itzg/minecraft-server") { State = ContainerState.Running });
        await Panel.StartContainerMonitorAsync();

        await using var scope = Panel.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(Owner, name, containerName, Cancellation)).Value;
    }

    private static string[] LinesOf(IRenderedComponent<Logs> page) =>
        page.Find(".gd-log pre").TextContent is { Length: > 0 } text ? text.Split('\n') : [];
}

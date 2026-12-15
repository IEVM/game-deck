using Bunit;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;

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
        var monitor = await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        var page = Render<Servers>();
        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Running"));

        Panel.Containers.BreakConnection();

        page.WaitForAssertion(() => StateOf(page, "minecraft").ShouldBe("Unknown"));
        page.Find(".mud-alert").TextContent.ShouldContain("cannot reach Docker");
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

    private async Task AdoptAsync(string name, string containerName)
    {
        await using var scope = Panel.CreateScope();
        var adopted = await scope.ServiceProvider.GetRequiredService<ServerManagement>()
            .AdoptAsync(Owner, name, containerName, Cancellation);
        adopted.Succeeded.ShouldBeTrue();
    }

    private static string StateOf(IRenderedComponent<Servers> page, string containerName) =>
        page.Find($"[data-server={containerName}] .mud-chip").TextContent.Trim();
}

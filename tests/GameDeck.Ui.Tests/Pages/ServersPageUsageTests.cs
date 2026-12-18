using Bunit;
using GameDeck.Core.Containers;
using GameDeck.Core.Usage;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>What the host and the servers use, on the Servers page, from the usage sampler.</summary>
public sealed partial class ServersPageTests
{
    [Fact]
    public async Task Everyone_sees_what_the_host_and_each_running_server_use()
    {
        Panel.Containers.HostMemory = Gib(16);
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server")
        {
            State = ContainerState.Running,
            Memory = Gib(6),
            Cpu = 2,
        });
        Panel.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server")
        {
            State = ContainerState.Running,
            Memory = Gib(3),
            Cpu = 3,
            CpuLimit = 2,
        });
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        await AdoptAsync("Enshrouded", "enshrouded");
        await AdoptAsync("Valheim", "valheim");
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await SignInAsync(friend);
        Panel.StartUsageSampler();

        var page = Render<Servers>();
        page.WaitForAssertion(() => UsedBy(page, "minecraft").ShouldBe("Uses 6 GiB"));

        // The page watching, the next sample comes sooner, and with it the rates.
        Panel.Time.Advance(UsageSampler.WatchedInterval);

        page.WaitForAssertion(() => UsedBy(page, "minecraft").ShouldBe("Uses 6 GiB and 25 % of the CPU"));
        page.Find("[data-server=minecraft] [data-over-plan]").TextContent.Trim().ShouldBe("More than the 4 GiB it is planned for.");
        page.FindAll("[data-server=minecraft] [data-throttled]").ShouldBeEmpty();
        UsedBy(page, "enshrouded").ShouldBe("Uses 3 GiB and 25 % of the CPU");
        page.Find("[data-server=enshrouded] [data-throttled]").TextContent.Trim().ShouldBe("Its CPU limit held it back 100 % of the time.");
        page.FindAll("[data-server=enshrouded] [data-over-plan]").ShouldBeEmpty();
        page.FindAll("[data-server=valheim] [data-used]").ShouldBeEmpty();
        page.Find("[data-usage] [data-stat=cpu]").TextContent.ShouldContain("50 %");
    }

    [Fact]
    public async Task The_last_minutes_are_charted_with_a_line_for_each_server_that_ran()
    {
        Panel.Containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        await Panel.StartContainerMonitorAsync();
        await AdoptAsync("Minecraft", "minecraft");
        await AdoptAsync("Valheim", "valheim");
        var sampler = Panel.StartUsageSampler();
        await Eventually.TrueAsync(() => sampler.Recent.Count == 1);

        var page = Render<Servers>();
        page.WaitForAssertion(() => page.Find("[data-usage-charts]").TextContent.ShouldContain("The charts fill in as the panel measures."));

        Panel.Time.Advance(UsageSampler.WatchedInterval);

        page.WaitForAssertion(() => page.FindAll("[data-legend] [data-line]").Select(line => line.TextContent).ShouldBe(["Whole host", "Minecraft"]));
        page.FindAll("[data-chart]").Count.ShouldBe(2);
    }

    [Fact]
    public async Task Usage_is_sampled_more_often_only_while_the_page_is_open()
    {
        var sampler = Panel.StartUsageSampler();
        await Eventually.TrueAsync(() => sampler.Recent.Count == 1);

        var page = Render<Servers>();
        page.WaitForAssertion(() => page.Find("[data-usage] [data-stat=memory]"));
        Panel.Time.Advance(UsageSampler.WatchedInterval);
        await Eventually.TrueAsync(() => sampler.Recent.Count == 2);

        await DisposeComponentsAsync();

        // A second at a time, so a sample taken too soon would show as taken too soon.
        for (var second = 0; second < UsageSampler.Interval.TotalSeconds; second++)
        {
            Panel.Time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(TimeSpan.FromMilliseconds(20), Cancellation);
        }

        await Eventually.TrueAsync(() => sampler.Recent.Count == 3);
        sampler.Recent[^1].At.ShouldBe(sampler.Recent[^2].At + UsageSampler.Interval);
    }

    private static string UsedBy(IRenderedComponent<Servers> page, string containerName) =>
        page.FindAll($"[data-server={containerName}] [data-used]") is [var used] ? used.TextContent.Trim() : "";
}

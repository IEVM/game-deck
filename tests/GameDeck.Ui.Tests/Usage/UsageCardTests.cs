using Bunit;
using GameDeck.Core;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using GameDeck.Ui.Components.Usage;
using MudBlazor.Services;

namespace GameDeck.Ui.Tests.Usage;

public sealed class UsageCardTests : BunitContext
{
    private static readonly HostSample _host = new(
        Memory: MemorySize.FromGibibytes(16),
        MemoryUsed: MemorySize.FromGibibytes(10),
        SwapUsed: MemorySize.Zero,
        Cores: 8,
        CpuPercent: 50,
        CpuWaitPercent: 2.5,
        MemoryWaitPercent: 0,
        Load: 4);

    public UsageCardTests() => Services.AddMudServices();

    [Fact]
    public void Says_it_is_measuring_before_the_first_sample()
    {
        var card = Render<UsageCard>();

        card.Find("[data-usage]").TextContent.ShouldContain("Measuring…");
    }

    [Fact]
    public void Shows_what_the_host_uses()
    {
        var card = Show(_host);

        Stat(card, "memory").ShouldBe("RAM 10 GiB of 16 GiB");
        Stat(card, "cpu").ShouldBe("CPU 50 % of 8 cores");
        Stat(card, "load").ShouldBe("Load 4");
        card.FindAll("[data-stat=swap]").ShouldBeEmpty();
        card.Find("[data-waits]").TextContent.ShouldBe("Tasks waited for a core 2.5 % of the time, and for memory 0 %.");
        card.Find("[data-waits]").ClassList.ShouldNotContain("mud-warning-text");
        card.FindAll("[data-servers-unread]").ShouldBeEmpty();
    }

    [Fact]
    public void Shows_swap_once_the_host_uses_some()
    {
        var card = Show(_host with { SwapUsed = MemorySize.FromMebibytes(512) });

        Stat(card, "swap").ShouldBe("Swap 512 MiB");
    }

    [Fact]
    public void A_rate_not_measured_yet_is_left_open()
    {
        var card = Show(_host with { CpuPercent = null, CpuWaitPercent = null, MemoryWaitPercent = null });

        Stat(card, "cpu").ShouldBe("CPU … of 8 cores");
        card.FindAll("[data-waits]").ShouldBeEmpty();
    }

    [Theory]
    [InlineData(10.0, 0.0)]
    [InlineData(0.0, 12.5)]
    public void Waiting_that_is_felt_in_games_is_a_warning(double cpuWait, double memoryWait)
    {
        var card = Show(_host with { CpuWaitPercent = cpuWait, MemoryWaitPercent = memoryWait });

        card.Find("[data-waits]").ClassList.ShouldContain("mud-warning-text");
    }

    [Fact]
    public void Says_only_what_is_counted_where_the_kernel_counts_one_wait()
    {
        var card = Show(_host with { CpuWaitPercent = null });

        card.Find("[data-waits]").TextContent.ShouldBe("Tasks waited for memory 0 % of the time.");
    }

    [Fact]
    public void Says_when_the_host_or_the_servers_could_not_be_read()
    {
        var card = Render<UsageCard>(parameters => parameters.Add(
            card => card.Sample,
            new UsageSample(DateTimeOffset.UnixEpoch, null, ServersRead: false, new Dictionary<ServerId, ServerSample>())));

        card.Find("[data-unread]").TextContent.ShouldContain("could not read what the host uses");
        card.Find("[data-servers-unread]").TextContent.ShouldContain("Docker cannot be asked");
    }

    private IRenderedComponent<UsageCard> Show(HostSample host) =>
        Render<UsageCard>(parameters => parameters.Add(
            card => card.Sample,
            new UsageSample(DateTimeOffset.UnixEpoch, host, ServersRead: true, new Dictionary<ServerId, ServerSample>())));

    private static string Stat(IRenderedComponent<UsageCard> card, string name) =>
        string.Join(' ', card.Find($"[data-stat={name}]").TextContent.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
}

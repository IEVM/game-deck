using Bunit;
using GameDeck.Core;
using GameDeck.Core.Backups;
using GameDeck.Core.Catalog;
using GameDeck.Core.Updates;
using GameDeck.Simulation.Catalog;
using GameDeck.Simulation.Updates;
using GameDeck.Testing;
using GameDeck.Ui.Components.Layout;
using GameDeck.Ui.Tests.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Ui.Tests.Layout;

public sealed class NavMenuTests : PageTests
{
    protected override void ConfigurePanel(IServiceCollection services) =>
        services.AddSingleton(new InstalledRelease(Version("2026.12.16.2")));

    [Fact]
    public void Those_signed_in_see_the_release()
    {
        var menu = Render<NavMenu>();

        menu.Find(".gd-nav-version").TextContent.ShouldBe($"GameDeck {PanelVersion.Current}");
    }

    [Fact]
    public async Task Only_the_owner_finds_the_catalog_the_backups_and_the_updates()
    {
        var menu = Render<NavMenu>();
        menu.Find("a[href=catalog]").TextContent.Trim().ShouldBe("Catalog");
        menu.Find("a[href=backups]").TextContent.Trim().ShouldBe("Backups");
        menu.Find("a[href=updates]").TextContent.Trim().ShouldBe("Updates");

        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await SignInAsync(friend);

        var theirs = Render<NavMenu>();
        theirs.FindAll("a[href=catalog]").ShouldBeEmpty();
        theirs.FindAll("a[href=backups]").ShouldBeEmpty();
        theirs.FindAll("a[href=updates]").ShouldBeEmpty();
    }

    [Fact]
    public async Task Marks_backups_while_a_check_has_found_a_problem()
    {
        BackupDestinationId id;
        await using (var scope = Panel.CreateScope())
        {
            var added = await scope.ServiceProvider.GetRequiredService<BackupDestinations>().AddAsync(
                Owner, "Second SSD", new FolderBackupLocation("gamedeck"), BackupPassword.Generate(), Cancellation);
            id = added.Value.Destination.Id;
        }

        Render<NavMenu>().FindAll("[data-check-failed]").ShouldBeEmpty();
        await Panel.Provider.GetRequiredService<IBackupCheckStore>().SetAsync(new BackupCheck(id, Panel.Time.GetUtcNow(), "Checking it failed."), Cancellation);
        var menu = Render<NavMenu>();
        menu.Find("a[href=backups] [data-check-failed]").GetAttribute("aria-label").ShouldBe("A backup check found a problem");

        await using (var scope = Panel.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<BackupChecks>().CheckNowAsync(Owner, id, Cancellation)).Succeeded.ShouldBeTrue();
        }

        menu.WaitForAssertion(() => menu.FindAll("[data-check-failed]").ShouldBeEmpty());
    }

    [Fact]
    public async Task Marks_the_catalog_while_a_newer_version_waits_for_the_owner()
    {
        var downloads = Panel.Provider.GetRequiredService<CatalogDownloads>();
        var menu = Render<NavMenu>();
        menu.FindAll("[data-catalog-waits]").ShouldBeEmpty();

        var waiting = Panel.Provider.GetRequiredService<SimulatedCatalogFeed>().Publish("2026.12.19.1", SampleCatalog.Manifests());
        await downloads.RefreshAsync(Cancellation);

        menu.WaitForAssertion(() => menu.Find("a[href=catalog] [data-catalog-waits]").GetAttribute("aria-label").ShouldBe("A newer catalog version waits"));
        Render<NavMenu>().FindAll("a[href=catalog] [data-catalog-waits]").ShouldHaveSingleItem();

        await using (var scope = Panel.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<CatalogVersions>().UseAsync(Owner, waiting.Version, Cancellation)).Succeeded.ShouldBeTrue();
        }

        menu.WaitForAssertion(() => menu.FindAll("[data-catalog-waits]").ShouldBeEmpty());
    }

    [Fact]
    public async Task Marks_the_updates_once_the_schedule_finds_a_newer_release()
    {
        var releases = Panel.Provider.GetRequiredService<SimulatedReleaseFeed>();
        var scheduler = Panel.Provider.GetRequiredService<UpdateScheduler>();
        await Panel.Provider.GetRequiredService<IUpdateScheduleStore>()
            .SetAsync(new UpdateSchedule(Checks: true, Installs: false, InstallHour: 4), Cancellation);
        releases.Latest = Released("2026.12.16.2");
        await scheduler.TickAsync(Cancellation);
        var menu = Render<NavMenu>();
        menu.FindAll("[data-newer-release]").ShouldBeEmpty();

        releases.Latest = Released("2026.12.17.1");
        Panel.Time.Advance(UpdateScheduler.CheckInterval);
        await scheduler.TickAsync(Cancellation);

        menu.WaitForAssertion(() => menu.Find("a[href=updates] [data-newer-release]").GetAttribute("aria-label").ShouldBe("A newer release is out"));
    }

    [Fact]
    public void Others_do_not()
    {
        SignOut();

        var menu = Render<NavMenu>();

        menu.FindAll(".gd-nav-version").ShouldBeEmpty();
    }

    private static Release Released(string version) =>
        new(Version(version), new Uri("https://github.com/IEVM/game-deck/releases"), DateTimeOffset.UnixEpoch);

    private static ReleaseVersion Version(string text) =>
        ReleaseVersion.TryParse(text, out var version) ? version : throw new FormatException(text);
}

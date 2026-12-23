using AngleSharp.Dom;
using Bunit;
using GameDeck.Core.Updates;
using GameDeck.Simulation.Updates;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>On a panel that runs release 2026.12.16.2, next to the simulated updater.</summary>
public sealed class UpdatesPageTests : PageTests
{
    private static readonly ReleaseVersion _installed = Version("2026.12.16.2");
    private static readonly ReleaseVersion _newer = Version("2026.12.17.1");
    private static readonly Uri _notes = new("https://github.com/IEVM/game-deck/releases/tag/2026.12.17.1");

    private SimulatedUpdater Updater => Panel.Provider.GetRequiredService<SimulatedUpdater>();

    private SimulatedReleaseFeed Releases => Panel.Provider.GetRequiredService<SimulatedReleaseFeed>();

    private UpdateScheduler Scheduler => Panel.Provider.GetRequiredService<UpdateScheduler>();

    protected override void ConfigurePanel(IServiceCollection services) =>
        services.AddSingleton(new InstalledRelease(_installed));

    [Fact]
    public void Shows_the_release_that_runs_and_that_nothing_was_updated_yet()
    {
        var page = Render<Updates>();

        page.WaitForAssertion(() => page.Find("[data-history]").TextContent.ShouldContain("No updates yet."));
        page.Find("[data-installed]").TextContent.ShouldBe("2026.12.16.2");
        page.Find("[data-status]").TextContent.ShouldContain("No update yet.");
        page.FindAll("[data-update]").ShouldBeEmpty();
        page.FindAll("[data-no-updater]").ShouldBeEmpty();
    }

    [Fact]
    public void Shows_that_nothing_happens_on_its_own_at_first()
    {
        var page = Render<Updates>();

        page.WaitForElement("[data-schedule] input[data-checks]").HasAttribute("checked").ShouldBeFalse();
        page.Find("input[data-installs]").HasAttribute("disabled").ShouldBeTrue();
        page.Find("[data-save-schedule]").HasAttribute("disabled").ShouldBeTrue();
        page.Find("[data-clock]").TextContent.ShouldContain($"On the host's clock: {TimeZoneInfo.Utc.DisplayName}.");
        page.FindAll("[data-checked]").ShouldBeEmpty();
    }

    [Fact]
    public async Task The_owner_has_it_install_new_releases_at_an_hour()
    {
        var page = Render<Updates>();

        page.WaitForElement("input[data-checks]").Change(true);
        page.Find("input[data-installs]").Change(true);
        var hour = page.FindComponent<MudSelect<int>>();
        await page.InvokeAsync(() => hour.Instance.ValueChanged.InvokeAsync(5));
        page.Find("[data-save-schedule]").Click();

        page.WaitForAssertion(() => page.Find("[data-saved]").TextContent.ShouldBe("Saved."));
        page.Find("[data-save-schedule]").HasAttribute("disabled").ShouldBeTrue();
        page.Find("[data-checked]").TextContent.Trim().ShouldBe("Checks within a minute.");
        (await ScheduleAsync()).ShouldBe(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 5));
        page.WaitForAssertion(() => page.Find("[data-history]").TextContent.ShouldContain("No updates yet."));
    }

    [Fact]
    public async Task Turning_checks_off_turns_installing_off()
    {
        await Panel.Provider.GetRequiredService<IUpdateScheduleStore>()
            .SetAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 4), Cancellation);
        var page = Render<Updates>();

        page.WaitForElement("input[data-checks]").Change(false);

        page.Find("input[data-installs]").HasAttribute("checked").ShouldBeFalse();
        page.Find("input[data-installs]").HasAttribute("disabled").ShouldBeTrue();
        page.Find("[data-save-schedule]").HasAttribute("disabled").ShouldBeFalse();
    }

    [Fact]
    public async Task Shows_the_newest_release_the_schedule_found_and_when()
    {
        Releases.Latest = new Release(_newer, _notes, DateTimeOffset.UnixEpoch);
        Panel.Time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("GameDeck/Test", TimeSpan.FromHours(1), "(UTC+01:00) Test Time", "Test Standard Time"));
        await Panel.Provider.GetRequiredService<IUpdateScheduleStore>()
            .SetAsync(new UpdateSchedule(Checks: true, Installs: false, InstallHour: 4), Cancellation);
        var page = Render<Updates>();
        page.WaitForElement("[data-checked]").TextContent.Trim().ShouldBe("Checks within a minute.");

        await Scheduler.TickAsync(Cancellation);

        page.WaitForAssertion(() => page.Find("[data-latest]").TextContent.ShouldStartWith("2026.12.17.1"));
        page.Find("[data-update]").TextContent.Trim().ShouldBe("Update to 2026.12.17.1");
        page.Find("[data-checked]").TextContent.Trim().ShouldBe("Last checked at 13:00.");
        page.Find("[data-clock]").TextContent.ShouldContain("On the host's clock: (UTC+01:00) Test Time.");
    }

    [Fact]
    public void Checking_shows_a_newer_release_with_its_notes()
    {
        Releases.Latest = new Release(_newer, _notes, new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero));
        var page = Render<Updates>();

        page.Find("[data-check]").Click();

        page.WaitForAssertion(() => page.Find("[data-latest]").TextContent.ShouldStartWith("2026.12.17.1"));
        page.Find("[data-latest] a").GetAttribute("href").ShouldBe(_notes.ToString());
        page.Find("[data-update]").TextContent.Trim().ShouldBe("Update to 2026.12.17.1");
    }

    [Fact]
    public void Checking_says_so_when_this_is_the_newest_release()
    {
        Releases.Latest = new Release(_installed, _notes, DateTimeOffset.UnixEpoch);
        var page = Render<Updates>();

        page.Find("[data-check]").Click();

        page.WaitForAssertion(() => page.Find("[data-up-to-date]").TextContent.ShouldBe("This is the newest release."));
        page.FindAll("[data-update]").ShouldBeEmpty();
    }

    [Fact]
    public void Checking_says_why_it_failed()
    {
        Releases.Latest = null;
        var page = Render<Updates>();

        page.Find("[data-check]").Click();

        page.WaitForAssertion(() => page.Find("[data-error]").TextContent.ShouldContain(UpdateErrors.FeedUnreachable.Message));
    }

    [Fact]
    public void Updating_asks_first_and_then_asks_the_updater()
    {
        Releases.Latest = new Release(_newer, _notes, DateTimeOffset.UnixEpoch);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Updates>();
        page.Find("[data-check]").Click();

        page.WaitForElement("[data-update]").Click();
        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog").TextContent.ShouldContain("goes back to 2026.12.16.2"));
        ButtonIn(dialogs.Find(".mud-dialog"), "Cancel").Click();
        Updater.Requests.ShouldBeEmpty();

        page.Find("[data-update]").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Update").Click();

        page.WaitForAssertion(() => page.Find("[data-history]").TextContent.ShouldContain("Asked for an update to release 2026.12.17.1"));
        Updater.Requests.ShouldBe([_newer]);
    }

    [Fact]
    public void Says_why_the_updater_could_not_be_asked()
    {
        Releases.Latest = new Release(_newer, _notes, DateTimeOffset.UnixEpoch);
        Updater.Refusal = UpdateErrors.MayNotAsk;
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Updates>();
        page.Find("[data-check]").Click();

        page.WaitForElement("[data-update]").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Update").Click();

        page.WaitForAssertion(() => page.Find("[data-error]").TextContent.ShouldContain(UpdateErrors.MayNotAsk.Message));
        page.Find("[data-history]").TextContent.ShouldContain("Could not install release 2026.12.17.1");
        page.Find("[data-update]").HasAttribute("disabled").ShouldBeFalse();
    }

    [Fact]
    public async Task Follows_the_update_and_lists_how_it_ended()
    {
        Releases.Latest = new Release(_newer, _notes, DateTimeOffset.UnixEpoch);
        var monitor = Panel.StartUpdateMonitor();
        var page = Render<Updates>();
        page.Find("[data-check]").Click();
        page.WaitForElement("[data-update]");

        var installing = Status(UpdateState.Installing, "Installing release 2026.12.17.1.");
        Updater.Status = installing;
        await PolledUntilAsync(() => monitor.Status == installing);
        page.WaitForAssertion(() => page.Find("[data-state]").TextContent.Trim().ShouldBe("Installing"));
        page.Find("[data-message]").TextContent.ShouldBe("Installing release 2026.12.17.1.");
        page.Find("[data-update]").HasAttribute("disabled").ShouldBeTrue();

        var rolledBack = Status(UpdateState.RolledBack, "Release 2026.12.17.1 did not start, so 2026.12.16.2 runs again.");
        Updater.Status = rolledBack;
        await PolledUntilAsync(() => monitor.Status == rolledBack);
        page.WaitForAssertion(() => page.Find("[data-state]").TextContent.Trim().ShouldBe("Rolled back"));
        page.WaitForAssertion(() => page.Find("[data-history]").TextContent
            .ShouldContain("Went back to the previous release, as release 2026.12.17.1 did not start or did not work"));
        page.Find("[data-update]").HasAttribute("disabled").ShouldBeFalse();
    }

    [Fact]
    public void Without_an_updater_it_says_how_to_update_instead()
    {
        Updater.IsAvailable = false;
        Releases.Latest = new Release(_newer, _notes, DateTimeOffset.UnixEpoch);
        var page = Render<Updates>();

        page.Find("[data-check]").Click();

        page.WaitForAssertion(() => page.Find("[data-latest]").TextContent.ShouldStartWith("2026.12.17.1"));
        page.Find("[data-no-updater]").TextContent.ShouldBe(UpdateErrors.NoUpdater.Message);
        page.FindAll("[data-update]").ShouldBeEmpty();

        // It can still check on its own, but not install.
        page.Find("input[data-checks]").Change(true);
        page.Find("input[data-installs]").HasAttribute("disabled").ShouldBeTrue();
    }

    private async Task<UpdateSchedule?> ScheduleAsync() =>
        await Panel.Provider.GetRequiredService<IUpdateScheduleStore>().FindAsync(Cancellation);

    private static ReleaseVersion Version(string text) =>
        ReleaseVersion.TryParse(text, out var version) ? version : throw new FormatException(text);

    private static UpdaterStatus Status(UpdateState state, string message) =>
        new(state, "2026.12.17.1", message, new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));

    private static IElement ButtonIn(IElement scope, string text) =>
        scope.QuerySelectorAll("button").Single(button => button.TextContent.Trim() == text);

    // The monitor reads the updater once at the start and then every interval of the panel's clock.
    private Task PolledUntilAsync(Func<bool> condition) =>
        Eventually.TrueAsync(() =>
        {
            Panel.Time.Advance(UpdateMonitor.Interval);
            return condition();
        });
}

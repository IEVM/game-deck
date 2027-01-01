using AngleSharp.Dom;
using Bunit;
using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Simulation.Backups;
using GameDeck.Ui.Components.Pages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

public sealed class BackupsPageTests : PageTests
{
    private const string Earlier = "the password of the old panel";

    private SimulatedBackupStore Backups => Panel.Provider.GetRequiredService<SimulatedBackupStore>();

    [Fact]
    public async Task The_first_destination_brings_a_new_password_once_the_owner_has_kept_it()
    {
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Backups>();
        page.WaitForElement("[data-none]");

        OpenAdd(page, dialogs);
        dialogs.Find("input[data-field=name]").Input("Second SSD");
        var password = dialogs.Find("[data-new-password]").TextContent;
        password.ShouldMatch("^[a-km-zA-HJ-NP-Z2-9]{5}(-[a-km-zA-HJ-NP-Z2-9]{5}){5}$");
        AddButton(dialogs).HasAttribute("disabled").ShouldBeTrue();
        dialogs.Find("input[data-field=kept]").Change(true);
        dialogs.Find("form").Submit();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").ShouldBeEmpty());
        page.WaitForAssertion(() => page.Find("[data-destination]").TextContent.ShouldBe("Second SSD"));
        page.Markup.ShouldNotContain(password);
        (await Backups.OpenAsync(new BackupRepository(new FolderBackupLocation("gamedeck"), password), Cancellation)).Succeeded.ShouldBeTrue();

        // Later destinations take the same password, which is not shown again.
        OpenAdd(page, dialogs);
        dialogs.FindAll("[data-new-password], input[data-password]").ShouldBeEmpty();
    }

    [Fact]
    public async Task The_first_destination_may_bring_the_password_of_backups_made_before()
    {
        (await Backups.CreateAsync(new BackupRepository(new FolderBackupLocation("gamedeck"), Earlier), Cancellation)).Succeeded.ShouldBeTrue();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Backups>();

        OpenAdd(page, dialogs);
        dialogs.Find("input[data-field=name]").Input("Second SSD");
        dialogs.Find("input[data-password=earlier]").Click();
        dialogs.WaitForElement("input[data-field=password]").Input("wrong");
        dialogs.Find("form").Submit();

        // Refused, the dialog stays open and says why.
        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog .mud-alert").TextContent
            .ShouldBe(BackupErrors.WrongPassword(new FolderBackupLocation("gamedeck")).Message));

        dialogs.Find("input[data-field=password]").Input(Earlier);
        dialogs.Find("form").Submit();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").ShouldBeEmpty());
        page.WaitForAssertion(() => page.Find("[data-destination]").TextContent.ShouldBe("Second SSD"));
    }

    [Fact]
    public void Without_a_backups_folder_destinations_are_b2_buckets()
    {
        Backups.HasBackupsFolder = false;
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Backups>();

        OpenAdd(page, dialogs);
        dialogs.Find("input[data-kind=folder]").HasAttribute("disabled").ShouldBeTrue();
        dialogs.Find("[data-no-backups-folder]");
        dialogs.Find("input[data-field=name]").Input("Cloud");
        dialogs.Find("input[data-field=bucket]").Input("homelab-backups");
        dialogs.Find("input[data-field=key-id]").Input("0055id");
        dialogs.Find("input[data-field=key]").Input("K005secret");
        dialogs.Find("input[data-field=kept]").Change(true);
        dialogs.Find("form").Submit();

        page.WaitForAssertion(() => RowOf(page, "Cloud").TextContent.ShouldContain("The folder gamedeck of the B2 bucket homelab-backups"));
        RowOf(page, "Cloud").TextContent.ShouldContain("0055id");
        page.Markup.ShouldNotContain("K005secret");
    }

    [Fact]
    public async Task The_owner_renames_replaces_the_key_of_pauses_resumes_and_removes_a_destination()
    {
        await AddAsync("Cloud", new B2BackupLocation("homelab-backups", "gamedeck", "0055id", "K005secret"));
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Backups>();
        page.WaitForElement("[data-destination]");

        ButtonIn(RowOf(page, "Cloud"), "Rename").Click();
        dialogs.WaitForElement("input[data-field=name]").Input("B2");
        dialogs.Find("form").Submit();
        page.WaitForAssertion(() => page.Find("[data-destination]").TextContent.ShouldBe("B2"));

        ButtonIn(RowOf(page, "B2"), "Replace key").Click();
        dialogs.WaitForElement("input[data-field=key-id]").Input("0055new");
        dialogs.Find("input[data-field=key]").Input("K005new");
        dialogs.Find("form").Submit();
        page.WaitForAssertion(() => RowOf(page, "B2").TextContent.ShouldContain("0055new"));

        ButtonIn(RowOf(page, "B2"), "Pause").Click();
        page.WaitForAssertion(() => RowOf(page, "B2").TextContent.ShouldContain("Paused"));
        ButtonIn(RowOf(page, "B2"), "Resume").Click();
        page.WaitForAssertion(() => RowOf(page, "B2").TextContent.ShouldContain("Active"));

        ButtonIn(RowOf(page, "B2"), "Remove").Click();
        var asked = dialogs.WaitForElement(".mud-dialog");
        asked.TextContent.ShouldContain("The backups already there stay");
        ButtonIn(asked, "Remove").Click();
        page.WaitForElement("[data-none]");

        var actions = await Panel.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(10, BackupDestinations.Actions, Cancellation);
        actions.Select(entry => entry.Action).ShouldBe(
        [
            ActivityAction.BackupDestinationRemoved,
            ActivityAction.BackupDestinationResumed,
            ActivityAction.BackupDestinationPaused,
            ActivityAction.BackupDestinationKeyReplaced,
            ActivityAction.BackupDestinationRenamed,
            ActivityAction.BackupDestinationAdded,
        ]);
    }

    [Fact]
    public async Task The_owner_sets_which_backups_the_destinations_keep()
    {
        var page = Render<Backups>();
        page.WaitForElement("[data-retention]");
        page.Find("[data-keeping]").TextContent.Trim().ShouldStartWith(
            "Each destination keeps, of each server, the last 10 backups, and the newest of each of the last 14 days, 8 weeks and 12 months that have one.");
        page.Find("[data-save-retention]").HasAttribute("disabled").ShouldBeTrue();

        page.Find("input[data-keep=last]").Input("3");
        page.Find("input[data-keep=weekly]").Input("0");
        page.Find("input[data-keep=monthly]").Input("1");
        page.Find("[data-keeping]").TextContent.Trim().ShouldStartWith(
            "Each destination keeps, of each server, the last 3 backups, and the newest of each of the last 14 days and 1 month that have one.");
        page.Find("[data-save-retention]").Click();

        page.WaitForElement("[data-saved]");
        page.Find("[data-save-retention]").HasAttribute("disabled").ShouldBeTrue();
        await using var scope = Panel.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<BackupRetentionPolicy>().LoadAsync(Owner, Cancellation)).Value
            .ShouldBe(new BackupRetention(Last: 3, Daily: 14, Weekly: 0, Monthly: 1));
    }

    [Fact]
    public void A_policy_that_keeps_nothing_is_not_saved()
    {
        var page = Render<Backups>();
        page.WaitForElement("[data-retention]");

        foreach (var count in new[] { "last", "daily", "weekly", "monthly" })
        {
            page.Find($"input[data-keep={count}]").Input("0");
        }

        page.Find("[data-keeping]").TextContent.Trim().ShouldBe(BackupRetentionPolicy.Invalid.Message);
        page.Find("[data-save-retention]").HasAttribute("disabled").ShouldBeTrue();
    }

    [Fact]
    public async Task The_owner_sets_when_a_servers_newest_backup_is_old_or_turns_it_off()
    {
        var page = Render<Backups>();
        page.WaitForElement("[data-old-backup-flag]");
        page.Find("input[data-old-backup-days]").GetAttribute("value").ShouldBe("7");
        page.Find("[data-save-old-backup]").HasAttribute("disabled").ShouldBeTrue();

        page.Find("input[data-old-backup-days]").Input("3");
        page.Find("[data-save-old-backup]").Click();
        page.WaitForElement("[data-old-backup-flag] [data-saved]");
        (await OldBackupFlagAsync()).ShouldBe(new OldBackupFlag(3));

        page.Find("input[data-old-backup-on]").Change(false);
        page.Find("input[data-old-backup-days]").HasAttribute("disabled").ShouldBeTrue();
        page.Find("[data-save-old-backup]").Click();
        page.WaitForElement("[data-old-backup-flag] [data-saved]");
        (await OldBackupFlagAsync()).ShouldBe(OldBackupFlag.Off);
        (await Panel.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(10, [ActivityAction.OldBackupFlagChanged], Cancellation))
            .Select(entry => entry.Details).ShouldBe(["off", "after 3 days"]);
    }

    [Theory]
    [InlineData("0", 1)]
    [InlineData("400", OldBackupFlag.Most)]
    public async Task Days_are_held_from_1_to_a_year(string typed, int saved)
    {
        var page = Render<Backups>();
        page.WaitForElement("[data-old-backup-flag]");

        page.Find("input[data-old-backup-days]").Input(typed);
        page.Find("[data-save-old-backup]").Click();

        page.WaitForElement("[data-old-backup-flag] [data-saved]");
        (await OldBackupFlagAsync()).ShouldBe(new OldBackupFlag(saved));
    }

    [Fact]
    public async Task Check_now_checks_a_destination_and_shows_how_it_went()
    {
        await AddAsync("Second SSD", new FolderBackupLocation("gamedeck"));
        var page = Render<Backups>();
        page.WaitForAssertion(() => page.Find("[data-last-check='Second SSD']").TextContent.Trim().ShouldBe("Not yet"));

        page.Find("[data-check-now='Second SSD']").Click();

        page.WaitForAssertion(() => page.Find("[data-last-check='Second SSD']").TextContent.ShouldContain("Passed"));
        page.FindAll("[data-check-failed]").ShouldBeEmpty();
        (await Panel.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(1, Cancellation))[0].Action.ShouldBe(ActivityAction.BackupChecked);
    }

    [Fact]
    public async Task A_failed_check_stays_on_the_page_until_one_passes()
    {
        await AddAsync("Second SSD", new FolderBackupLocation("gamedeck"));
        var id = await IdOfAsync("Second SSD");
        await Panel.Provider.GetRequiredService<IBackupCheckStore>().SetAsync(
            new BackupCheck(id, Panel.Time.GetUtcNow(), "Checking it failed: repository contains errors."),
            Cancellation);
        var page = Render<Backups>();

        var alert = page.WaitForElement("[data-check-failed='Second SSD']");
        alert.TextContent.ShouldContain("found a problem: Checking it failed: repository contains errors.");
        page.Find("[data-last-check='Second SSD']").TextContent.ShouldContain("Failed");

        page.Find("[data-check-now='Second SSD']").Click();

        // Both at once: the page may render the destinations anew between them.
        page.WaitForAssertion(() =>
        {
            page.Find("[data-last-check='Second SSD']").TextContent.ShouldContain("Passed");
            page.FindAll("[data-check-failed]").ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task Settings_stored_with_another_secret_key_are_forgotten_once_the_owner_confirms()
    {
        await AddAsync("Second SSD", new FolderBackupLocation("gamedeck"));
        await using (var context = Panel.CreateDbContext())
        {
            await context.Database.ExecuteSqlAsync($"UPDATE BackupPassword SET SealedPassword = x'00'", Cancellation);
        }

        var dialogs = Render<MudDialogProvider>();
        var page = Render<Backups>();

        page.WaitForElement("[data-locked]").TextContent.ShouldContain(BackupDestinationErrors.Locked.Message);
        page.FindAll("[data-destination]").ShouldBeEmpty();
        ButtonIn(page.Find("[data-locked]"), "Forget the backup settings").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Forget").Click();

        page.WaitForElement("[data-none]");
        page.FindAll("[data-locked]").ShouldBeEmpty();
    }

    private static void OpenAdd(IRenderedComponent<Backups> page, IRenderedComponent<MudDialogProvider> dialogs)
    {
        page.WaitForAssertion(() => ButtonIn(page.Find(".gd-card"), "Add destination").Click());
        dialogs.WaitForElement("input[data-field=name]");
    }

    private static IElement AddButton(IRenderedComponent<MudDialogProvider> dialogs) =>
        ButtonIn(dialogs.Find(".mud-dialog"), "Add destination");

    private static IElement RowOf(IRenderedComponent<Backups> page, string name) =>
        page.FindAll("tr").Single(row => row.QuerySelector("[data-destination]")?.TextContent == name);

    private static IElement ButtonIn(IElement scope, string text) =>
        scope.QuerySelectorAll("button").Single(button => button.TextContent.Trim() == text);

    private async Task<BackupDestinationId> IdOfAsync(string name)
    {
        await using var scope = Panel.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<BackupDestinations>().ListAsync(Owner, Cancellation)).Value.Destinations.Single(destination => destination.Name == name).Id;
    }

    private async Task AddAsync(string name, BackupLocation location)
    {
        await using var scope = Panel.CreateScope();
        var added = await scope.ServiceProvider.GetRequiredService<BackupDestinations>().AddAsync(Owner, name, location, Earlier, Cancellation);
        added.Succeeded.ShouldBeTrue(added.Error?.Message);
    }

    private async Task<OldBackupFlag> OldBackupFlagAsync()
    {
        await using var scope = Panel.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<OldBackupFlagSetting>().LoadAsync(Owner, Cancellation)).Value;
    }
}

public sealed class BackupsPageWithoutSecretKeyTests : PageTests
{
    protected override bool HasSecretKey => false;

    [Fact]
    public void Says_backups_need_the_secret_key_and_offers_nothing_to_add()
    {
        var page = Render<Backups>();

        page.WaitForElement("[data-no-secret-key]").TextContent.ShouldBe(BackupDestinationErrors.NoSecretKey.Message);
        page.FindAll("button").ShouldNotContain(button => button.TextContent.Trim() == "Add destination");
    }
}

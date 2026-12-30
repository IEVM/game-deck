using Bunit;
using GameDeck.Core.Backups;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using GameDeck.Ui.GameData;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>Valheim's backups in its World… dialog, restored from a folder of the backups folder.</summary>
public sealed partial class ServersPageTests
{
    // A day and two hours before the clock, which stands at 2026-12-14 12:00 UTC.
    private static DateTimeOffset ValheimBackedUp { get; } = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_owner_restores_a_backup_after_saying_what_it_does()
    {
        var server = await ValheimAsync(ContainerState.Running);
        await AddBackupDestinationAsync();
        await BackUpValheimAsync(server);
        WorldFiles.Remove(ValheimWorld);
        WorldFiles.AddFile($"{ValheimWorld}/broken.db", 10);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=valheim] [data-world-button]").Click();
        var row = dialogs.WaitForElement($"[data-backup='{ValheimBackedUp.ToUnixTimeSeconds()}']");
        row.TextContent.ShouldContain("13 Dec 2026 10:00 · 1 day ago");
        row.TextContent.ShouldContain("By hand · in 1 destination");
        row.TextContent.ShouldContain("3 MiB");
        ButtonIn(row, "Restore").Click();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").Count.ShouldBe(2));
        var confirm = dialogs.FindAll(".mud-dialog")[^1];
        confirm.TextContent.ShouldContain("Restore the world of Valheim from a backup?");
        confirm.TextContent.ShouldContain("The panel will stop it, put back the world from 13 Dec 2026 10:00 and start it again.");
        ButtonIn(confirm, "Restore").Click();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").ShouldBeEmpty());
        await Eventually.TrueAsync(() => Panel.Provider.GetRequiredService<ServerOperations>().Find(server.Id) is null);
        WorldFiles.Files().ShouldContain($"{ValheimWorld}/today.db");
        WorldFiles.Files().ShouldContain($"{ValheimWorld}.backup-20261214-120000/broken.db");
        page.WaitForAssertion(() => StateOf(page, "valheim").ShouldBe("Running"));
    }

    [Fact]
    public async Task Each_backup_can_be_downloaded_with_a_form_the_browser_posts()
    {
        var server = await ValheimAsync(ContainerState.Running);
        await AddBackupDestinationAsync();
        await BackUpValheimAsync(server);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=valheim] [data-world-button]").Click();
        var row = dialogs.WaitForElement($"[data-backup='{ValheimBackedUp.ToUnixTimeSeconds()}']");

        var form = row.QuerySelector("form[data-download]").ShouldNotBeNull();
        form.GetAttribute("method").ShouldBe("post");
        form.GetAttribute("action").ShouldBe(BackupDownloadEndpoint.Path(server.Id, ValheimBackedUp));
        form.QuerySelector("input[name=__RequestVerificationToken]").ShouldNotBeNull();
        ButtonIn(form, "Download").GetAttribute("type").ShouldBe("submit");
    }

    [Fact]
    public async Task Without_destinations_the_dialog_says_where_they_are_added()
    {
        await ValheimAsync(ContainerState.Running);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=valheim] [data-world-button]").Click();

        dialogs.WaitForElement("[data-no-destinations]").TextContent.ShouldBe("No backup destinations yet. The owner can add them on the Backups page.");
    }

    [Fact]
    public async Task A_destination_that_cannot_be_reached_is_counted_not_named()
    {
        var server = await ValheimAsync(ContainerState.Running);
        await AddBackupDestinationAsync();
        await BackUpValheimAsync(server);
        BackupStore.Disconnect(BackupFolder);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=valheim] [data-world-button]").Click();

        dialogs.WaitForElement("[data-unreachable]").TextContent.Trim().ShouldBe("1 backup destination could not be reached, so its backups are not listed.");
        dialogs.Find("[data-no-backups]").TextContent.ShouldBe("No backups of this world yet.");
    }

    private async Task BackUpValheimAsync(ServerSummary server)
    {
        var made = await BackupStore.BackUpAsync(
            new BackupRepository(BackupFolder, "the backup password the owner kept"),
            new BackupRequest(server.Id, ValheimWorld, BackupReason.ByHand, ValheimBackedUp),
            Cancellation);
        made.Succeeded.ShouldBeTrue(made.Error?.Message);
    }
}

using Bunit;
using GameDeck.Core.Backups;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>A server's card saying that its newest backup is old, or that there is none.</summary>
public sealed partial class ServersPageTests
{
    [Fact]
    public async Task A_card_says_when_its_newest_backup_is_old_or_there_is_none_to_everyone_who_sees_it()
    {
        var server = await EnshroudedAsync(ContainerState.Running);
        await AddBackupDestinationAsync();
        var asOwner = Render<Servers>();
        asOwner.WaitForAssertion(() => OldBackupOf(asOwner).ShouldBe("No backup yet"));

        await NoteBackupAsync(server, daysAgo: 9);
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await AllowAsync(friend, server, ServerPermissions.Start);
        await SignInAsync(friend);
        var asFriend = Render<Servers>();
        asFriend.WaitForAssertion(() => OldBackupOf(asFriend).ShouldBe("Newest backup 9 days ago"));

        await NoteBackupAsync(server, daysAgo: 1);
        var page = Render<Servers>();
        page.WaitForElement("[data-server=enshrouded] [data-world]");
        page.FindAll("[data-server=enshrouded] [data-old-backup]").ShouldBeEmpty();
    }

    [Fact]
    public async Task Backing_up_takes_the_flag_off_the_card()
    {
        await EnshroudedAsync(ContainerState.Running);
        await AddBackupDestinationAsync();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();
        page.WaitForAssertion(() => OldBackupOf(page).ShouldBe("No backup yet"));

        page.Find("[data-server=enshrouded] [data-back-up]").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Back up").Click();

        page.WaitForAssertion(() => page.FindAll("[data-server=enshrouded] [data-old-backup]").ShouldBeEmpty());
    }

    [Fact]
    public async Task No_card_says_so_without_a_destination_or_with_the_flag_off()
    {
        await EnshroudedAsync(ContainerState.Running);
        var page = Render<Servers>();
        page.WaitForElement("[data-server=enshrouded] [data-world]");
        page.FindAll("[data-old-backup]").ShouldBeEmpty();

        await AddBackupDestinationAsync();
        await using (var scope = Panel.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<OldBackupFlagSetting>().SetAsync(Owner, OldBackupFlag.Off, Cancellation)).Succeeded.ShouldBeTrue();
        }

        page = Render<Servers>();
        page.WaitForElement("[data-server=enshrouded] [data-back-up]");
        page.FindAll("[data-old-backup]").ShouldBeEmpty();
    }

    private static string OldBackupOf(IRenderedComponent<Servers> page) =>
        page.Find("[data-server=enshrouded] [data-old-backup]").TextContent;

    private Task NoteBackupAsync(ServerSummary server, int daysAgo) =>
        Panel.Provider.GetRequiredService<INewestBackupStore>().RecordAsync(server.Id, Panel.Time.GetUtcNow().AddDays(-daysAgo), Cancellation);
}

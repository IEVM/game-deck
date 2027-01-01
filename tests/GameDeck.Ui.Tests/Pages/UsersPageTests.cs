using AngleSharp.Dom;
using Bunit;
using GameDeck.Core;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

public sealed class UsersPageTests : PageTests
{
    [Fact]
    public async Task The_owner_changes_what_a_friend_may_do_with_each_server()
    {
        var minecraft = await AdoptAsync("Minecraft", "minecraft");
        await AdoptAsync("Valheim", "valheim");
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Users>();

        OpenPermissions(page, dialogs, "anna");
        IsTicked(dialogs, "minecraft", ServerPermissions.Start).ShouldBeTrue();
        IsTicked(dialogs, "minecraft", ServerPermissions.Logs).ShouldBeFalse();
        IsTicked(dialogs, "minecraft", ServerPermissions.Files).ShouldBeFalse();
        IsTicked(dialogs, "minecraft", ServerPermissions.Configure).ShouldBeFalse();
        IsTicked(dialogs, "minecraft", ServerPermissions.Players).ShouldBeFalse();
        Tick(dialogs, "minecraft", ServerPermissions.Logs, true);
        Tick(dialogs, "minecraft", ServerPermissions.Files, true);
        Tick(dialogs, "minecraft", ServerPermissions.Configure, true);
        Tick(dialogs, "minecraft", ServerPermissions.Players, true);
        Tick(dialogs, "valheim", ServerPermissions.Start, false);
        ButtonIn(dialogs.Find(".mud-dialog"), "Save").Click();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").ShouldBeEmpty());
        (await ListForAsync(friend)).ShouldBe(new Dictionary<ServerId, ServerPermissions>
        {
            [minecraft.Id] = ServerPermissions.Start | ServerPermissions.Logs | ServerPermissions.Files | ServerPermissions.Configure | ServerPermissions.Players,
        });
    }

    [Fact]
    public async Task Cancelling_changes_nothing()
    {
        var minecraft = await AdoptAsync("Minecraft", "minecraft");
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Users>();

        OpenPermissions(page, dialogs, "anna");
        Tick(dialogs, "minecraft", ServerPermissions.StopRestart, true);
        ButtonIn(dialogs.Find(".mud-dialog"), "Cancel").Click();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").ShouldBeEmpty());
        (await ListForAsync(friend))[minecraft.Id].ShouldBe(ServerPermissions.Start);
    }

    [Fact]
    public async Task A_refused_change_keeps_the_dialog_open_and_says_why()
    {
        var minecraft = await AdoptAsync("Minecraft", "minecraft");
        await Panel.CreateFriendAsync(Owner, "anna");
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Users>();
        OpenPermissions(page, dialogs, "anna");

        // Removed elsewhere while the dialog was open.
        await using (var scope = Panel.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ServerManagement>().RemoveAsync(Owner, minecraft.Id, Cancellation);
        }

        Tick(dialogs, "minecraft", ServerPermissions.Logs, true);
        ButtonIn(dialogs.Find(".mud-dialog"), "Save").Click();

        dialogs.WaitForAssertion(() => dialogs.Find(".mud-dialog .mud-alert").TextContent.ShouldBe(ServerErrors.NotFound.Message));
    }

    private static void OpenPermissions(IRenderedComponent<Users> page, IRenderedComponent<MudDialogProvider> dialogs, string userName)
    {
        page.WaitForAssertion(() => page.FindAll("tr").ShouldContain(row => row.TextContent.Contains(userName)));
        var row = page.FindAll("tr").Single(row => row.TextContent.Contains(userName));
        ButtonIn(row, "Permissions").Click();
        dialogs.WaitForElement("[data-permission]");
    }

    private static bool IsTicked(IRenderedComponent<MudDialogProvider> dialogs, string containerName, ServerPermissions permission) =>
        dialogs.Find($"tr[data-server={containerName}] input[data-permission={permission}]").HasAttribute("checked");

    private static void Tick(IRenderedComponent<MudDialogProvider> dialogs, string containerName, ServerPermissions permission, bool ticked) =>
        dialogs.Find($"tr[data-server={containerName}] input[data-permission={permission}]").Change(ticked);

    private static IElement ButtonIn(IElement scope, string text) =>
        scope.QuerySelectorAll("button").Single(button => button.TextContent.Trim() == text);

    private async Task<ServerSummary> AdoptAsync(string name, string containerName)
    {
        await using var scope = Panel.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(Owner, name, containerName, Cancellation)).Value;
    }

    private async Task<IReadOnlyDictionary<ServerId, ServerPermissions>> ListForAsync(Actor friend)
    {
        await using var scope = Panel.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<ServerAccess>().ListForFriendAsync(Owner, friend.UserId!.Value, Cancellation)).Value;
    }
}

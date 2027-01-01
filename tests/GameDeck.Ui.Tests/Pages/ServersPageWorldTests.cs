using Bunit;
using GameDeck.Core;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using GameDeck.Ui.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>
/// A server's world from its card, restored and uploaded: Valheim, with its world in
/// valheim/data/worlds_local and an undo point of it from the day before.
/// </summary>
public sealed partial class ServersPageTests
{
    private const string ValheimWorld = "valheim/data/worlds_local";
    private const string ValheimYesterday = ValheimWorld + ".backup-20261213-090000";

    private const string Valheim = """
        schema: 1
        id: valheim
        name: Valheim
        world:
          folder: worlds_local
          marker: "*.db"
        """;

    private SimulatedGameFiles WorldFiles => Panel.Provider.GetRequiredService<SimulatedGameFiles>();

    [Fact]
    public async Task The_owner_restores_an_undo_point_after_saying_what_it_does()
    {
        var server = await ValheimAsync(ContainerState.Running);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=valheim] [data-world-button]").Click();
        var world = dialogs.WaitForElement(".mud-dialog");
        dialogs.WaitForAssertion(() => world.QuerySelector("[data-world]")!.TextContent.Trim().ShouldBe($"The world is in {ValheimWorld}, 3 MiB."));
        world.QuerySelector($"[data-point='{ValheimYesterday}']")!.TextContent.ShouldContain("13 Dec 2026 09:00 · 1 day ago");
        ButtonIn(world.QuerySelector($"[data-point='{ValheimYesterday}']")!, "Restore").Click();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").Count.ShouldBe(2));
        var confirm = dialogs.FindAll(".mud-dialog")[^1];
        confirm.TextContent.ShouldContain("The panel will stop it, put back the world from 13 Dec 2026 09:00 and start it again.");
        ButtonIn(confirm, "Restore").Click();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").ShouldBeEmpty());
        await Eventually.TrueAsync(() => Panel.Provider.GetRequiredService<ServerOperations>().Find(server.Id) is null);
        WorldFiles.Files().ShouldContain($"{ValheimWorld}/yesterday.db");
        WorldFiles.Files().ShouldContain($"{ValheimWorld}.backup-20261214-120000/today.db");
        page.WaitForAssertion(() => StateOf(page, "valheim").ShouldBe("Running"));
    }

    [Fact]
    public async Task Cancelling_the_restore_changes_nothing()
    {
        await ValheimAsync(ContainerState.Exited);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=valheim] [data-world-button]").Click();
        ButtonIn(dialogs.WaitForElement($"[data-point='{ValheimYesterday}']"), "Restore").Click();
        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").Count.ShouldBe(2));
        var confirm = dialogs.FindAll(".mud-dialog")[^1];
        confirm.TextContent.ShouldContain("It stays off. The panel will put back the world from 13 Dec 2026 09:00.");
        ButtonIn(confirm, "Cancel").Click();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").Count.ShouldBe(1));
        WorldFiles.Files().ShouldContain($"{ValheimWorld}/today.db");
    }

    [Fact]
    public async Task A_world_without_undo_points_says_so()
    {
        await ValheimAsync(ContainerState.Running);
        WorldFiles.Remove(ValheimYesterday);
        WorldFiles.Remove(ValheimWorld);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=valheim] [data-world-button]").Click();

        dialogs.WaitForElement("[data-no-points]");
        dialogs.Find("[data-world]").TextContent.Trim().ShouldBe($"There is no world in {ValheimWorld} yet.");
    }

    [Fact]
    public async Task A_world_is_restored_or_uploaded_only_while_the_server_runs_or_is_stopped()
    {
        await ValheimAsync(ContainerState.Paused);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<Servers>();

        page.WaitForElement("[data-server=valheim] [data-world-button]").Click();

        dialogs.WaitForElement("[data-hint]");
        ButtonIn(dialogs.Find($"[data-point='{ValheimYesterday}']"), "Restore").HasAttribute("disabled").ShouldBeTrue();
        dialogs.Find("[data-upload] input[type=file]").HasAttribute("disabled").ShouldBeTrue();
        ButtonIn(dialogs.Find("[data-upload]"), "Upload").HasAttribute("disabled").ShouldBeTrue();
    }

    [Fact]
    public async Task Only_who_may_change_its_files_sees_its_world()
    {
        var server = await ValheimAsync(ContainerState.Running);
        var (friend, _) = await Panel.CreateFriendAsync(Owner, "anna");
        await GrantWorldAsync(friend, server, ServerPermissions.All & ~ServerPermissions.Files);
        await SignInAsync(friend);

        var page = Render<Servers>();
        page.WaitForAssertion(() => ButtonsIn(page.Find("[data-server=valheim]")).ShouldBe(["Restart", "Stop", "Schedule…"]));

        await GrantWorldAsync(friend, server, ServerPermissions.Files);
        var withFiles = Render<Servers>();
        withFiles.WaitForAssertion(() => ButtonsIn(withFiles.Find("[data-server=valheim]")).ShouldBe(["World…"]));
    }

    private async Task GrantWorldAsync(Actor friend, ServerSummary server, ServerPermissions permissions)
    {
        await using var scope = Panel.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(Owner, friend.UserId!.Value, server.Id, permissions, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task<ServerSummary> ValheimAsync(ContainerState state)
    {
        Panel.Containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server") { State = state });
        await Panel.UseCatalogAsync([new CatalogFile("valheim.yaml", Valheim)]);
        await Panel.StartContainerMonitorAsync();
        WorldFiles.AddFile($"{ValheimWorld}/today.db", 3L * 1024 * 1024);
        WorldFiles.AddFile($"{ValheimYesterday}/yesterday.db", 2L * 1024 * 1024);
        var server = await AdoptAsync("Valheim", "valheim");
        await using var scope = Panel.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(Owner, server.Id, "valheim", "valheim/data", Cancellation)).Succeeded.ShouldBeTrue();
        return server;
    }
}

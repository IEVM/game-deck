using AngleSharp.Dom;
using Bunit;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Ui.Components.Pages;
using GameDeck.Ui.Components.Servers;
using GameDeck.Ui.GameData;
using Microsoft.JSInterop;
using MudBlazor;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>
/// Uploading a world from the World… dialog of Valheim. The browser's side, which sends the
/// file, is world-upload.js; here its answers are set up, as the browser would give them.
/// </summary>
public sealed partial class ServersPageTests
{
    private static readonly WorldUploadFile _worldZip = new("world.zip", 3L * 1024 * 1024);

    [Fact]
    public async Task The_owner_uploads_a_world_after_saying_what_it_does()
    {
        var server = await ValheimAsync(ContainerState.Running);
        var script = UploadScript(_worldZip);
        script.Setup<WorldUploadEnd>("upload", _ => true).SetResult(new(WorldUploadEnd.Answered, 202, null));
        var dialogs = Render<MudDialogProvider>();
        var world = OpenWorld(dialogs);

        Choose(world);
        ButtonIn(world, "Upload").Click();

        var confirm = Confirmation(dialogs);
        confirm.TextContent.ShouldContain("Replace the world of Valheim?");
        confirm.TextContent.ShouldContain("The panel will take in world.zip and check it first. Then everyone playing on it is disconnected until it is back");
        ButtonIn(confirm, "Replace").Click();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").ShouldBeEmpty());
        var sent = script.Invocations["upload"].ShouldHaveSingleItem().Arguments;
        sent[1].ShouldBe(WorldUploadEndpoint.Path(server.Id));
        sent[2].ShouldBe(WorldUploadEndpoint.TokenHeader);
        sent[3].ShouldBeOfType<string>().ShouldNotBeEmpty();
    }

    [Fact]
    public async Task While_it_uploads_the_dialog_shows_how_far_it_got_and_stays_open_until_cancelled()
    {
        await ValheimAsync(ContainerState.Exited);
        var script = UploadScript(_worldZip);
        var sending = script.Setup<WorldUploadEnd>("upload", _ => true);
        script.SetupVoid("cancel", _ => true).SetVoidResult();
        var dialogs = Render<MudDialogProvider>();
        var world = OpenWorld(dialogs);
        Choose(world);
        ButtonIn(world, "Upload").Click();
        var confirm = Confirmation(dialogs);
        confirm.TextContent.ShouldContain("It stays off; the panel will put the world from the zip in place.");
        ButtonIn(confirm, "Replace").Click();

        var progress = dialogs.WaitForElement("[data-upload-progress]");
        var component = (DotNetObjectReference<WorldUpload>)sending.Invocations.ShouldHaveSingleItem().Arguments[4]!;
        await component.Value.Progress(1024L * 1024);
        dialogs.WaitForAssertion(() => progress.TextContent.ShouldContain("33 %, 1 MiB of 3 MiB"));
        ButtonIn(dialogs.Find(".mud-dialog"), "Close").HasAttribute("disabled").ShouldBeTrue();

        ButtonIn(progress, "Cancel upload").Click();
        script.Invocations["cancel"].ShouldHaveSingleItem();
        sending.SetResult(new(WorldUploadEnd.Cancelled, 0, null));

        dialogs.WaitForAssertion(() => dialogs.FindAll("[data-upload-progress]").ShouldBeEmpty());
        dialogs.FindAll("[data-upload-error]").ShouldBeEmpty();
        ButtonIn(dialogs.Find(".mud-dialog"), "Close").HasAttribute("disabled").ShouldBeFalse();
    }

    [Theory]
    [InlineData(WorldUploadEnd.Answered, 400, "The upload is not a zip the panel can read.", "The upload is not a zip the panel can read.")]
    [InlineData(WorldUploadEnd.Answered, 502, null, "The panel answered 502 and did not take the upload. The server and its world are as they were.")]
    [InlineData(WorldUploadEnd.SignedOut, 200, null, "You are no longer signed in. Sign in again and upload the world once more.")]
    [InlineData(WorldUploadEnd.Broken, 0, null, "The upload broke off before the panel had all of it. The server and its world are as they were.")]
    public async Task An_upload_the_panel_did_not_take_says_why(string outcome, int status, string? message, string shown)
    {
        await ValheimAsync(ContainerState.Running);
        var script = UploadScript(_worldZip);
        script.Setup<WorldUploadEnd>("upload", _ => true).SetResult(new(outcome, status, message));
        var dialogs = Render<MudDialogProvider>();
        var world = OpenWorld(dialogs);
        Choose(world);
        ButtonIn(world, "Upload").Click();
        ButtonIn(Confirmation(dialogs), "Replace").Click();

        dialogs.WaitForAssertion(() => dialogs.Find("[data-upload-error]").TextContent.Trim().ShouldBe(shown));
        dialogs.FindAll(".mud-dialog").Count.ShouldBe(1);
    }

    [Fact]
    public async Task Cancelling_the_question_sends_nothing()
    {
        await ValheimAsync(ContainerState.Running);
        var script = UploadScript(_worldZip);
        var dialogs = Render<MudDialogProvider>();
        var world = OpenWorld(dialogs);
        Choose(world);
        ButtonIn(world, "Upload").Click();

        ButtonIn(Confirmation(dialogs), "Cancel").Click();

        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").Count.ShouldBe(1));
        script.Invocations["upload"].ShouldBeEmpty();
    }

    [Fact]
    public async Task A_zip_larger_than_the_panel_takes_is_not_sent()
    {
        await ValheimAsync(ContainerState.Running);
        UploadScript(new WorldUploadFile("huge.zip", WorldUploadLimits.Default.MostBytes + 1));
        var dialogs = Render<MudDialogProvider>();
        var world = OpenWorld(dialogs);

        Choose(world);

        dialogs.WaitForAssertion(() => dialogs.Find("[data-upload-error]").TextContent.Trim().ShouldBe(WorldUploadErrors.TooLarge(WorldUploadLimits.Default.MostBytes).Message));
        ButtonIn(world, "Upload").HasAttribute("disabled").ShouldBeTrue();
    }

    [Fact]
    public async Task A_script_that_fails_says_so()
    {
        await ValheimAsync(ContainerState.Running);
        JSInterop.SetupModule(WorldUploadScript.Module).Setup<WorldUploadFile?>("chosen", _ => true).SetException(new JSException("blocked"));
        var dialogs = Render<MudDialogProvider>();
        var world = OpenWorld(dialogs);

        Choose(world);

        dialogs.WaitForAssertion(() => dialogs.Find("[data-upload-error]").TextContent.Trim().ShouldBe("The panel's upload script did not run. Reload the page and try again."));
        ButtonIn(world, "Upload").HasAttribute("disabled").ShouldBeTrue();
    }

    /// <summary>The script, as a browser in which this file was chosen answers.</summary>
    private BunitJSModuleInterop UploadScript(WorldUploadFile chosen)
    {
        var script = JSInterop.SetupModule(WorldUploadScript.Module);
        script.Setup<WorldUploadFile?>("chosen", _ => true).SetResult(chosen);
        return script;
    }

    private IElement OpenWorld(IRenderedComponent<MudDialogProvider> dialogs)
    {
        Render<Servers>().WaitForElement("[data-server=valheim] [data-world-button]").Click();
        dialogs.WaitForElement("[data-upload]");
        return dialogs.Find(".mud-dialog");
    }

    private static void Choose(IElement world) => world.QuerySelector("[data-upload] input[type=file]")!.Change("C:\\fakepath\\world.zip");

    /// <summary>The dialog that asks before the upload.</summary>
    private static IElement Confirmation(IRenderedComponent<MudDialogProvider> dialogs)
    {
        dialogs.WaitForAssertion(() => dialogs.FindAll(".mud-dialog").Count.ShouldBe(2));
        return dialogs.FindAll(".mud-dialog")[^1];
    }
}

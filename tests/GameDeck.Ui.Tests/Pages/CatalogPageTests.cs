using AngleSharp.Dom;
using Bunit;
using GameDeck.Core.Catalog;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Catalog;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using CatalogPage = GameDeck.Ui.Components.Pages.Catalog;

namespace GameDeck.Ui.Tests.Pages;

/// <summary>With the catalog's releases in memory: the sample catalog, Minecraft and Enshrouded, and a newer one.</summary>
public sealed class CatalogPageTests : PageTests
{
    private static readonly CatalogFile _minecraft = SampleCatalog.Manifests().Single(file => file.Name == "minecraft.yaml");
    private static readonly CatalogFile _valheim = new("valheim.yaml", """
        schema: 1
        id: valheim
        name: Valheim
        world:
          folder: worlds_local
          marker: "*.db"
        """);

    private SimulatedCatalogFeed Feed => Panel.Provider.GetRequiredService<SimulatedCatalogFeed>();

    [Fact]
    public void Says_that_no_version_is_in_use_or_waits_at_first()
    {
        var page = Render<CatalogPage>();

        page.WaitForElement("[data-none-in-use]").TextContent.ShouldBe("No version yet. GameDeck knows no games until you use one.");
        page.Find("[data-none-waiting]").TextContent.ShouldBe("No newer version waits.");
        page.FindAll("[data-use]").ShouldBeEmpty();
        page.FindAll("[data-changes]").ShouldBeEmpty();
    }

    [Fact]
    public void Checking_shows_the_newer_version_what_it_changes_and_its_notes_as_written()
    {
        Feed.Publish("2026.12.19.1", SampleCatalog.Manifests(), "Adds <b>Minecraft</b> and Enshrouded.\n\nMore to come.");
        var page = Render<CatalogPage>();

        page.WaitForElement("[data-check]").Click();

        page.WaitForAssertion(() => page.Find("[data-waiting] [data-version]").TextContent.ShouldStartWith("2026.12.19.1"));
        page.Find("[data-waiting] [data-version] a").GetAttribute("href").ShouldBe("https://github.com/IEVM/game-deck-catalog/releases/tag/2026.12.19.1");
        page.Find("[data-summary]").TextContent.ShouldBe("2 added");
        page.Find("[data-use]").TextContent.Trim().ShouldBe("Use version 2026.12.19.1");
        page.Find("[data-checked]").TextContent.ShouldStartWith("Checked at ");
        page.FindAll("[data-change]").Select(change => change.GetAttribute("data-change")).ShouldBe(["enshrouded", "minecraft"]);
        page.Find("[data-change=minecraft] [data-servers]").TextContent.ShouldBe("No server runs it.");

        // The notes are text, never markup.
        page.Find("[data-notes] pre").TextContent.ShouldBe("Adds <b>Minecraft</b> and Enshrouded.\n\nMore to come.");
        page.FindAll("[data-notes] b").ShouldBeEmpty();
    }

    [Fact]
    public async Task Shows_each_change_as_a_diff_and_who_runs_a_game_it_removes()
    {
        await Panel.UseSampleCatalogAsync();
        await AdoptAsync("Embervale", "enshrouded");
        await AdoptAsync("Survival", "minecraft");
        var changed = _minecraft with { Text = _minecraft.Text.Replace("marker: level.dat", "marker: level.dat_old", StringComparison.Ordinal) };
        await PublishAndRefreshAsync("2026.12.20.1", [changed, _valheim]);

        var page = Render<CatalogPage>();

        page.WaitForAssertion(() => page.Find("[data-summary]").TextContent.ShouldBe("1 added, 1 removed, 1 changed"));
        page.Find("[data-in-use] [data-games]").TextContent.ShouldBe("Enshrouded, Minecraft");
        page.Find("[data-change=enshrouded] [data-kind]").TextContent.Trim().ShouldBe("Removed");
        page.Find("[data-change=enshrouded] [data-kind]").ClassList.ShouldContain("mud-chip-color-warning");
        page.Find("[data-change=enshrouded] [data-servers]").TextContent.ShouldBe("Run by Embervale.");
        page.Find("[data-change=minecraft] [data-servers]").TextContent.ShouldBe("Run by Survival.");
        page.Find("[data-change=valheim] [data-kind]").ClassList.ShouldContain("mud-chip-color-info");

        page.Find("[data-change=minecraft] .mud-expand-panel-header").Click();
        var diff = page.WaitForElement("[data-change=minecraft] [data-diff]");
        diff.QuerySelectorAll("[data-line=removed] .gd-diff-text").Select(line => line.TextContent).ShouldBe(["  marker: level.dat"]);
        diff.QuerySelectorAll("[data-line=added] .gd-diff-text").Select(line => line.TextContent).ShouldBe(["  marker: level.dat_old"]);
        diff.QuerySelector("[data-skipped]")!.TextContent.ShouldBe("5 lines unchanged");
    }

    [Fact]
    public async Task Using_the_newer_version_asks_first_names_the_servers_whose_game_goes_and_logs_it()
    {
        await Panel.UseSampleCatalogAsync();
        await AdoptAsync("Embervale", "enshrouded");
        await AdoptAsync("Keep", "enshrouded");
        await PublishAndRefreshAsync("2026.12.20.1", [_minecraft, _valheim]);
        var dialogs = Render<MudDialogProvider>();
        var page = Render<CatalogPage>();

        page.WaitForElement("[data-use]").Click();
        var asked = dialogs.WaitForElement(".mud-dialog").TextContent;
        asked.ShouldContain("Use version 2026.12.20.1 of the catalog?");
        asked.ShouldContain("no longer keeps version 2026.12.01.1");
        asked.ShouldContain("It removes Enshrouded, which Embervale and Keep run");
        ButtonIn(dialogs.Find(".mud-dialog"), "Cancel").Click();
        page.Find("[data-in-use] [data-version]").TextContent.ShouldStartWith("2026.12.01.1");

        page.Find("[data-use]").Click();
        ButtonIn(dialogs.WaitForElement(".mud-dialog"), "Use").Click();

        page.WaitForAssertion(() => page.Find("[data-in-use] [data-version]").TextContent.ShouldStartWith("2026.12.20.1"));
        page.Find("[data-in-use] [data-games]").TextContent.ShouldBe("Minecraft, Valheim");
        page.Find("[data-none-waiting]").TextContent.ShouldBe("No newer version waits.");
        page.FindAll("[data-changes]").ShouldBeEmpty();
    }

    [Fact]
    public async Task Shows_a_version_it_refused_and_why_once()
    {
        await Panel.UseSampleCatalogAsync();
        Feed.Publish("2026.12.20.1", [_valheim with { Name = "viking.yaml" }]);
        var page = Render<CatalogPage>();

        page.WaitForElement("[data-check]").Click();

        page.WaitForAssertion(() => page.Find("[data-refused]").TextContent.Trim()
            .ShouldBe($"Version 2026.12.20.1 was not offered: {CatalogErrors.Misnamed("viking.yaml", "valheim").Message}"));
        page.FindAll("[data-error]").ShouldBeEmpty();
    }

    [Fact]
    public void Says_when_GitHub_cannot_be_asked()
    {
        var page = Render<CatalogPage>();

        page.WaitForElement("[data-check]").Click();

        page.WaitForAssertion(() => page.Find("[data-error]").TextContent.ShouldContain(CatalogErrors.FeedUnreachable.Message));
    }

    [Fact]
    public async Task Shows_a_version_the_hourly_check_finds_while_it_is_open()
    {
        var page = Render<CatalogPage>();
        page.WaitForElement("[data-none-waiting]");

        await PublishAndRefreshAsync("2026.12.19.1", SampleCatalog.Manifests());

        page.WaitForAssertion(() => page.Find("[data-waiting] [data-version]").TextContent.ShouldStartWith("2026.12.19.1"));
    }

    private async Task PublishAndRefreshAsync(string version, IEnumerable<CatalogFile> files)
    {
        Feed.Publish(version, files);
        (await Panel.Provider.GetRequiredService<CatalogDownloads>().RefreshAsync(Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task AdoptAsync(string name, string game)
    {
        await using var scope = Panel.CreateScope();
        var adopted = await scope.ServiceProvider.GetRequiredService<ServerManagement>()
            .AdoptAsync(Owner, name, name.ToLowerInvariant(), Cancellation);
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(Owner, adopted.Value.Id, game, null, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private static IElement ButtonIn(IElement scope, string text) =>
        scope.QuerySelectorAll("button").Single(button => button.TextContent.Trim() == text);
}

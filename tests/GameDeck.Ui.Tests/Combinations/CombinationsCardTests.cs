using AngleSharp.Dom;
using Bunit;
using GameDeck.Core.Combinations;
using GameDeck.Core.Servers;
using GameDeck.Ui.Components.Combinations;
using MudBlazor.Services;

namespace GameDeck.Ui.Tests.Combinations;

/// <summary>The card alone, given what to show, as the style guide gives it.</summary>
public sealed class CombinationsCardTests : BunitContext
{
    private static readonly ServerSummary _minecraft = new(ServerId.New(), "Minecraft", "minecraft", DateTimeOffset.UnixEpoch);
    private static readonly ServerSummary _valheim = new(ServerId.New(), "Valheim", "valheim", DateTimeOffset.UnixEpoch);
    private static readonly Combination _weekend = new(CombinationId.New(), "Weekend", new HashSet<ServerId> { _minecraft.Id, _valheim.Id });
    private static readonly Combination _allOff = new(CombinationId.New(), "All off", new HashSet<ServerId>());

    public CombinationsCardTests() => Services.AddMudServices();

    [Fact]
    public void Shows_nothing_until_the_combinations_are_known_and_nothing_to_a_friend_while_there_are_none()
    {
        Show(null, isOwner: true).FindAll("[data-combinations]").ShouldBeEmpty();
        Show([], isOwner: false).FindAll("[data-combinations]").ShouldBeEmpty();
        Show([], isOwner: true).Find("[data-combinations]").TextContent.ShouldContain("None yet.");
    }

    [Fact]
    public void Names_the_members_and_says_which_button_was_pressed()
    {
        var pressed = new List<string>();
        var card = Render<CombinationsCard>(parameters => parameters
            .Add(card => card.Combinations, [_weekend, _allOff])
            .Add(card => card.Servers, [_minecraft, _valheim])
            .Add(card => card.IsOwner, true)
            .Add(card => card.OnAdd, () => pressed.Add("add"))
            .Add(card => card.OnSwitch, (Combination combination) => pressed.Add($"switch {combination.Name}"))
            .Add(card => card.OnEdit, (Combination combination) => pressed.Add($"edit {combination.Name}"))
            .Add(card => card.OnRemove, (Combination combination) => pressed.Add($"remove {combination.Name}")));

        card.Find("[data-combination=Weekend] [data-members]").TextContent.ShouldBe("Minecraft, Valheim");
        card.Find("[data-combination='All off'] [data-members]").TextContent.ShouldBe("No servers: it stops them all");

        Button(card.Find("[data-combinations]"), "Add").Click();
        Button(card.Find("[data-combination=Weekend]"), "Switch").Click();
        Button(card.Find("[data-combination=Weekend]"), "Edit").Click();
        Button(card.Find("[data-combination='All off']"), "Remove").Click();

        pressed.ShouldBe(["add", "switch Weekend", "edit Weekend", "remove All off"]);
    }

    [Fact]
    public void While_one_switches_no_other_may_and_a_friend_may_only_switch()
    {
        var card = Render<CombinationsCard>(parameters => parameters
            .Add(card => card.Combinations, [_weekend, _allOff])
            .Add(card => card.Servers, [_minecraft, _valheim])
            .Add(card => card.Switching, _weekend.Id)
            .Add(card => card.Error, "Docker is gone.")
            .Add(card => card.Notice, "Nothing to change."));

        card.Find("[data-combination=Weekend] button").TextContent.Trim().ShouldBe("Switching…");
        card.FindAll("[data-combination] button").Select(button => button.HasAttribute("disabled")).ShouldBe([true, true]);
        card.Find("[aria-label='Switching to Weekend']").ShouldNotBeNull();
        card.Find(".mud-alert-text-error").TextContent.ShouldContain("Docker is gone.");
        card.Find("[data-notice]").TextContent.ShouldContain("Nothing to change.");
    }

    private IRenderedComponent<CombinationsCard> Show(IReadOnlyList<Combination>? combinations, bool isOwner) =>
        Render<CombinationsCard>(parameters => parameters
            .Add(card => card.Combinations, combinations)
            .Add(card => card.Servers, [_minecraft])
            .Add(card => card.IsOwner, isOwner));

    private static IElement Button(IElement within, string text) =>
        within.QuerySelectorAll("button").Single(button => button.TextContent.Trim() == text);
}

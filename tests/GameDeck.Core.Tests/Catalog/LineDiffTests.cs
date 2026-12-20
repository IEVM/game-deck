using System.Globalization;
using GameDeck.Core.Catalog;

namespace GameDeck.Core.Tests.Catalog;

public sealed class LineDiffTests
{
    [Fact]
    public void Keeps_every_line_of_the_same_text_numbered_in_both()
    {
        LineDiff.Compare("a\nb\n", "a\nb\n").ShouldBe(
        [
            new DiffLine(DiffKind.Kept, "a", 1, 1),
            new DiffLine(DiffKind.Kept, "b", 2, 2),
        ]);
    }

    [Fact]
    public void Marks_as_few_lines_changed_as_it_can_removed_before_added()
    {
        Said(LineDiff.Compare("a\nb\nc\nd\ne", "a\nc\nd\nx\ny\ne")).ShouldBe(
        [
            "  a 1 1",
            "- b 2 -",
            "  c 3 2",
            "  d 4 3",
            "+ x - 4",
            "+ y - 5",
            "  e 5 6",
        ]);
    }

    [Fact]
    public void Takes_a_changed_line_as_removed_and_added()
    {
        Said(LineDiff.Compare("name: Minecraft\nworld: a\n", "name: Minecraft\nworld: b\n")).ShouldBe(
        [
            "  name: Minecraft 1 1",
            "- world: a 2 -",
            "+ world: b - 2",
        ]);
    }

    [Fact]
    public void Finds_the_longest_run_of_shared_lines_between_changes_at_both_ends()
    {
        Said(LineDiff.Compare("x\na\nb\nc\ny", "a\nq\nb\nc\nz")).ShouldBe(
        [
            "- x 1 -",
            "  a 2 1",
            "+ q - 2",
            "  b 3 3",
            "  c 4 4",
            "- y 5 -",
            "+ z - 5",
        ]);
    }

    [Theory]
    [InlineData("a\r\nb\r\n", "a\nb")]
    [InlineData("a\nb\n", "a\nb")]
    public void Reads_lines_the_same_whatever_ends_them(string before, string after)
    {
        LineDiff.Compare(before, after).ShouldAllBe(line => line.Kind == DiffKind.Kept);
    }

    [Fact]
    public void Adds_every_line_of_a_new_text_and_removes_every_line_of_one_gone()
    {
        Said(LineDiff.Compare("", "a\nb\n")).ShouldBe(["+ a - 1", "+ b - 2"]);
        Said(LineDiff.Compare("a\nb\n", "")).ShouldBe(["- a 1 -", "- b 2 -"]);
        LineDiff.Compare("", "").ShouldBeEmpty();
    }

    [Fact]
    public void Past_its_limit_takes_the_lines_between_as_replaced_but_still_keeps_the_ends()
    {
        var before = string.Join('\n', ["start", .. Enumerable.Range(0, 1100).Select(line => $"old {line}"), "end"]);
        var after = string.Join('\n', ["start", .. Enumerable.Range(0, 1000).Select(line => $"new {line}"), "end"]);
        (1100L * 1000).ShouldBeGreaterThan(LineDiff.MaxComparisons);

        var lines = LineDiff.Compare(before, after);

        lines[0].ShouldBe(new DiffLine(DiffKind.Kept, "start", 1, 1));
        lines.Skip(1).Take(1100).ShouldAllBe(line => line.Kind == DiffKind.Removed);
        lines.Skip(1101).Take(1000).ShouldAllBe(line => line.Kind == DiffKind.Added);
        lines[^1].ShouldBe(new DiffLine(DiffKind.Kept, "end", 1102, 1002));
    }

    [Fact]
    public void Shows_each_change_with_the_kept_lines_around_it_and_counts_the_ones_left_out()
    {
        var lines = LineDiff.Compare(Numbered(1, 20), Numbered(1, 20).Replace("line 10\n", "line ten\n", StringComparison.Ordinal));

        var hunks = LineDiff.Hunks(lines, context: 3);

        hunks.Select(hunk => hunk.Skipped).ShouldBe([6, 7]);
        Said(hunks[0].Lines).ShouldBe(["  line 7 7 7", "  line 8 8 8", "  line 9 9 9", "- line 10 10 -", "+ line ten - 10", "  line 11 11 11", "  line 12 12 12", "  line 13 13 13"]);
        hunks[1].Lines.ShouldBeEmpty();
    }

    [Fact]
    public void Shows_changes_close_together_in_one_hunk_and_far_apart_in_two()
    {
        var close = LineDiff.Compare(Numbered(1, 20), Without(5, 12));
        var apart = LineDiff.Compare(Numbered(1, 20), Without(5, 13));

        // Six kept lines between, three for each change: shown whole. Seven: one left out.
        LineDiff.Hunks(close, context: 3).Select(hunk => (hunk.Skipped, hunk.Lines.Count)).ShouldBe([(1, 14), (5, 0)]);
        LineDiff.Hunks(apart, context: 3).Select(hunk => (hunk.Skipped, hunk.Lines.Count)).ShouldBe([(1, 7), (1, 7), (4, 0)]);
    }

    [Fact]
    public void Shows_a_text_wholly_added_in_one_hunk_and_without_context_only_the_changes()
    {
        var added = LineDiff.Hunks(LineDiff.Compare("", "a\nb"), context: 3).ShouldHaveSingleItem();
        added.Skipped.ShouldBe(0);
        Said(added.Lines).ShouldBe(["+ a - 1", "+ b - 2"]);

        var lines = LineDiff.Compare("a\nb\nc", "a\nx\nc");
        var hunks = LineDiff.Hunks(lines, context: 0);
        hunks.Select(hunk => hunk.Skipped).ShouldBe([1, 1]);
        Said(hunks[0].Lines).ShouldBe(["- b 2 -", "+ x - 2"]);
        hunks[1].Lines.ShouldBeEmpty();
    }

    [Fact]
    public void Has_no_hunks_for_a_text_left_as_it_was_but_the_lines_kept()
    {
        LineDiff.Hunks(LineDiff.Compare("a\nb", "a\nb"), context: 3).Select(hunk => (hunk.Skipped, hunk.Lines.Count)).ShouldBe([(2, 0)]);
        LineDiff.Hunks([], context: 3).ShouldBeEmpty();
    }

    private static string Numbered(int first, int last) =>
        string.Concat(Enumerable.Range(first, last - first + 1).Select(line => $"line {line}\n"));

    private static string Without(params int[] lines) =>
        string.Concat(Enumerable.Range(1, 20).Except(lines).Select(line => $"line {line}\n"));

    private static string[] Said(IEnumerable<DiffLine> lines) =>
        [.. lines.Select(line => $"{Sign(line.Kind)} {line.Text} {line.Before?.ToString(CultureInfo.InvariantCulture) ?? "-"} {line.After?.ToString(CultureInfo.InvariantCulture) ?? "-"}")];

    private static char Sign(DiffKind kind) => kind switch
    {
        DiffKind.Removed => '-',
        DiffKind.Added => '+',
        _ => ' ',
    };
}

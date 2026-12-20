using Bunit;
using GameDeck.Core.Catalog;
using GameDeck.Ui.Components.Catalog;

namespace GameDeck.Ui.Tests.Catalog;

public sealed class LineDiffViewTests : BunitContext
{
    [Fact]
    public void Numbers_each_line_marks_it_in_words_and_counts_the_kept_lines_left_out()
    {
        var lines = LineDiff.Compare("a\nb\nc\nd\ne\nf", "a\nb\nc\nd\nx\nf");

        var diff = Render<LineDiffView>(parameters => parameters
            .Add(view => view.Lines, lines)
            .Add(view => view.Context, 1));

        diff.FindAll("tbody tr").Select(row => string.Join("|", row.QuerySelectorAll("td").Select(cell => cell.TextContent.Trim()))).ShouldBe(
        [
            "3 lines unchanged",
            "4|4||d",
            "5||−Removed|e",
            "|5|+Added|x",
            "6|6||f",
        ]);
        diff.FindAll("[aria-hidden=true]").Select(sign => sign.TextContent).ShouldBe([" ", "−", "+", " "]);
    }

    [Fact]
    public void Says_one_line_unchanged_in_the_singular()
    {
        var diff = Render<LineDiffView>(parameters => parameters
            .Add(view => view.Lines, LineDiff.Compare("a\nb", "a\nx"))
            .Add(view => view.Context, 0));

        diff.Find("[data-skipped]").TextContent.Trim().ShouldBe("1 line unchanged");
    }
}

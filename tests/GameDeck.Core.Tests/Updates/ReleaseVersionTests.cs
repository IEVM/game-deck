using GameDeck.Core.Updates;

namespace GameDeck.Core.Tests.Updates;

public sealed class ReleaseVersionTests
{
    [Fact]
    public void Reads_a_release_number()
    {
        ReleaseVersion.TryParse("2026.12.16.12", out var version).ShouldBeTrue();

        version.Year.ShouldBe(2026);
        version.Month.ShouldBe(12);
        version.Day.ShouldBe(16);
        version.Number.ShouldBe(12);
        version.ToString().ShouldBe("2026.12.16.12");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("development")]
    [InlineData("latest")]
    [InlineData("2026.12.16")]
    [InlineData("2026.12.16.0")]
    [InlineData("2026.12.16.01")]
    [InlineData("2026.1.16.1")]
    [InlineData("2026.12.16.1234567")]
    [InlineData(" 2026.12.16.1")]
    [InlineData("2026.12.16.1\n")]
    [InlineData("2099.01.01.1-evil")]
    [InlineData("../../2026.12.16.1")]
    [InlineData("٢٠٢٦.12.16.1")]
    public void Refuses_anything_else(string? text) =>
        ReleaseVersion.TryParse(text, out _).ShouldBeFalse();

    [Theory]
    [InlineData("2026.12.16.1", "2026.12.16.2")]
    [InlineData("2026.12.16.9", "2026.12.16.10")]
    [InlineData("2026.12.16.9", "2026.12.17.1")]
    [InlineData("2026.12.31.10", "2027.01.01.1")]
    [InlineData("2026.09.30.1", "2026.10.01.1")]
    public void A_later_release_is_greater(string earlier, string later)
    {
        var (first, second) = (Parse(earlier), Parse(later));

        (second > first).ShouldBeTrue();
        (second >= first).ShouldBeTrue();
        (first < second).ShouldBeTrue();
        (first <= second).ShouldBeTrue();
        (first > second).ShouldBeFalse();
        first.CompareTo(second).ShouldBeLessThan(0);
    }

    [Fact]
    public void The_same_release_is_equal()
    {
        var (first, second) = (Parse("2026.12.16.1"), Parse("2026.12.16.1"));

        first.ShouldBe(second);
        (first <= second && first >= second).ShouldBeTrue();
        (first < second || first > second).ShouldBeFalse();
    }

    private static ReleaseVersion Parse(string text) =>
        ReleaseVersion.TryParse(text, out var version) ? version : throw new FormatException(text);
}

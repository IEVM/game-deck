using GameDeck.Core.Accounts;

namespace GameDeck.Core.Tests.Accounts;

public sealed class SetupCodeTests
{
    [Fact]
    public void Code_is_three_groups_of_five_unambiguous_characters()
    {
        new SetupCode().Value.ShouldMatch("^[A-HJ-NP-Z2-9]{5}-[A-HJ-NP-Z2-9]{5}-[A-HJ-NP-Z2-9]{5}$");
    }

    [Fact]
    public void Codes_differ_between_starts()
    {
        new SetupCode().Value.ShouldNotBe(new SetupCode().Value);
    }

    [Fact]
    public void Matches_a_copy_with_other_case_and_surrounding_spaces()
    {
        var code = new SetupCode();

        code.Matches($"  {code.Value.ToLowerInvariant()}\n").ShouldBeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("AAAAA-AAAAA-AAAAA")]
    public void Refuses_anything_else(string? candidate)
    {
        new SetupCode().Matches(candidate).ShouldBeFalse();
    }
}

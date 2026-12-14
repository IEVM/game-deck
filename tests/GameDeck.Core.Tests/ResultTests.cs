namespace GameDeck.Core.Tests;

public sealed class ResultTests
{
    private static readonly Error _refusal = new("test.refused", "Refused for the test.");

    [Fact]
    public void Success_has_no_error()
    {
        var result = Result.Success();

        result.Succeeded.ShouldBeTrue();
        result.Error.ShouldBeNull();
    }

    [Fact]
    public void An_error_converts_to_a_failed_result()
    {
        Result result = _refusal;

        result.Succeeded.ShouldBeFalse();
        result.Error.ShouldBe(_refusal);
    }

    [Fact]
    public void A_value_converts_to_a_successful_result()
    {
        Result<int> result = 42;

        result.Succeeded.ShouldBeTrue();
        result.Value.ShouldBe(42);
    }

    [Fact]
    public void Reading_the_value_of_a_failure_is_a_bug()
    {
        Result<int> result = _refusal;

        var exception = Should.Throw<InvalidOperationException>(() => result.Value);
        exception.Message.ShouldContain("test.refused");
    }
}

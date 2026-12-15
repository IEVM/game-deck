namespace GameDeck.Core.Tests;

public sealed class MemorySizeTests
{
    [Fact]
    public void Units_are_powers_of_two()
    {
        MemorySize.FromMebibytes(1).Bytes.ShouldBe(1024 * 1024);
        MemorySize.FromGibibytes(4).ShouldBe(MemorySize.FromMebibytes(4096));
        MemorySize.FromGibibytes(3.5m).ShouldBe(MemorySize.FromMebibytes(3584));
        MemorySize.FromMebibytes(3584).Gibibytes.ShouldBe(3.5m);
    }

    [Fact]
    public void Amounts_add_subtract_and_compare()
    {
        var four = MemorySize.FromGibibytes(4);
        var six = MemorySize.FromGibibytes(6);

        (four + six).ShouldBe(MemorySize.FromGibibytes(10));
        (four - six).ShouldBe(MemorySize.FromGibibytes(-2));
        (four < six).ShouldBeTrue();
        (six > four).ShouldBeTrue();
        (four <= MemorySize.FromMebibytes(4096)).ShouldBeTrue();
        (four >= six).ShouldBeFalse();
        four.CompareTo(six).ShouldBeLessThan(0);
    }

    [Fact]
    public void Amounts_that_do_not_fit_overflow_loudly()
    {
        Should.Throw<OverflowException>(() => MemorySize.FromGibibytes(long.MaxValue));
        Should.Throw<OverflowException>(() => new MemorySize(long.MaxValue) + new MemorySize(1));
    }

    [Theory]
    [InlineData(4L * 1024 * 1024 * 1024, "4 GiB")]
    [InlineData(3584L * 1024 * 1024, "3.5 GiB")]
    [InlineData(1024L * 1024 * 1024, "1 GiB")]
    [InlineData(512L * 1024 * 1024, "512 MiB")]
    [InlineData(0, "0 MiB")]
    [InlineData(-2L * 1024 * 1024 * 1024, "-2 GiB")]
    public void Amounts_read_in_the_largest_unit_that_fits(long bytes, string text) =>
        new MemorySize(bytes).ToString().ShouldBe(text);
}

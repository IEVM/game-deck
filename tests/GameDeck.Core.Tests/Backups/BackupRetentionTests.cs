using GameDeck.Core.Backups;

namespace GameDeck.Core.Tests.Backups;

public sealed class BackupRetentionTests
{
    [Fact]
    public void Keeps_about_a_year_unless_the_owner_says_otherwise()
    {
        BackupRetention.Default.ShouldBe(new BackupRetention(Last: 10, Daily: 14, Weekly: 8, Monthly: 12));
        BackupRetention.Default.IsValid.ShouldBeTrue();
        BackupRetention.Default.ToString().ShouldBe("last 10, daily 14, weekly 8, monthly 12");
    }

    [Theory]
    [InlineData(1, 0, 0, 0, true)]
    [InlineData(0, 0, 0, 1000, true)]
    [InlineData(0, 0, 0, 0, false)]
    [InlineData(-1, 14, 8, 12, false)]
    [InlineData(10, 1001, 8, 12, false)]
    [InlineData(10, 14, -1, 12, false)]
    [InlineData(10, 14, 8, 1001, false)]
    public void Keeps_from_none_to_a_thousand_of_each_and_some_backup(int last, int daily, int weekly, int monthly, bool valid) =>
        new BackupRetention(last, daily, weekly, monthly).IsValid.ShouldBe(valid);
}

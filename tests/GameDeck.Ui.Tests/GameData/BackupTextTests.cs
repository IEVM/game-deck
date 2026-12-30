using GameDeck.Core.Backups;
using GameDeck.Ui.GameData;

namespace GameDeck.Ui.Tests.GameData;

public sealed class BackupTextTests
{
    [Theory]
    [InlineData(10, 14, 8, 12, "the last 10 backups, and the newest of each of the last 14 days, 8 weeks and 12 months that have one")]
    [InlineData(1, 0, 0, 0, "the last backup")]
    [InlineData(0, 7, 0, 0, "the newest of each of the last 7 days that have one")]
    [InlineData(0, 0, 1, 1, "the newest of each of the last 1 week and 1 month that have one")]
    [InlineData(5, 0, 0, 6, "the last 5 backups, and the newest of each of the last 6 months that have one")]
    public void Says_what_a_policy_keeps(int last, int daily, int weekly, int monthly, string said) =>
        BackupText.Keeping(new BackupRetention(last, daily, weekly, monthly)).ShouldBe(said);
}

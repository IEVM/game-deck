using GameDeck.Core.Schedules;

namespace GameDeck.Core.Tests.Schedules;

public sealed class ServerScheduleTests
{
    [Fact]
    public void Is_off_until_set()
    {
        ServerSchedule.Off.IsOff.ShouldBeTrue();
        ServerSchedule.Off.IsValid.ShouldBeTrue();
        ServerSchedule.Off.BackupHours.ShouldBeEmpty();
        ServerSchedule.Off.ToString().ShouldBe("off");
    }

    [Theory]
    [InlineData(4, 24, new[] { 4 })]
    [InlineData(4, 12, new[] { 4, 16 })]
    [InlineData(22, 6, new[] { 4, 10, 16, 22 })]
    public void Backs_up_at_the_hour_and_every_interval_after(int hour, int every, int[] hours) =>
        new ServerSchedule(hour, every, null).BackupHours.ShouldBe(hours);

    [Fact]
    public void Says_what_it_does()
    {
        new ServerSchedule(4, 24, 5).ToString().ShouldBe("backs up every day at 04:00, restarts every day at 05:00");
        new ServerSchedule(22, 6, null).ToString().ShouldBe("backs up every 6 hours from 22:00");
        new ServerSchedule(null, 24, 0).ToString().ShouldBe("restarts every day at 00:00");
        new ServerSchedule(4, 24, 5, UpdateHour: 3).ToString().ShouldBe(
            "backs up every day at 04:00, updates the game every day at 03:00, restarts every day at 05:00");
        var updates = new ServerSchedule(null, 24, null, UpdateHour: 3);
        (updates.ToString(), updates.IsOff).ShouldBe(("updates the game every day at 03:00", false));
    }

    [Theory]
    [InlineData(0, 24, 23, true)]
    [InlineData(null, 12, null, true)]
    [InlineData(24, 24, null, false)]
    [InlineData(-1, 24, null, false)]
    [InlineData(4, 8, null, false)]
    [InlineData(null, 24, 24, false)]
    public void Has_hours_of_the_day_and_one_of_the_intervals(int? backup, int every, int? restart, bool valid) =>
        new ServerSchedule(backup, every, restart).IsValid.ShouldBe(valid);

    [Theory]
    [InlineData(0, true)]
    [InlineData(23, true)]
    [InlineData(24, false)]
    [InlineData(-1, false)]
    public void Updates_at_an_hour_of_the_day(int update, bool valid) =>
        new ServerSchedule(null, 24, null, UpdateHour: update).IsValid.ShouldBe(valid);
}

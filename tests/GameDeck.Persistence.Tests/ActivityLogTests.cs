using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

public sealed class ActivityLogTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lists_the_latest_recorded_entries_first()
    {
        await using var services = await TestServices.StartAsync();
        var log = services.Provider.GetRequiredService<IActivityLog>();
        var start = services.Time.GetUtcNow();
        var actor = new UserId(Guid.CreateVersion7());

        await log.RecordAsync(new ActivityEntry(start, ActivityAction.SignedIn, actor, "anna"), Cancellation);
        await log.RecordAsync(new ActivityEntry(start, ActivityAction.SignInFailed, null, null), Cancellation);
        await log.RecordAsync(new ActivityEntry(start.AddMinutes(2), ActivityAction.AccountCreated, actor, "anna", "zoe"), Cancellation);

        var recent = await log.ListRecentAsync(2, Cancellation);

        recent.Select(entry => entry.Action).ShouldBe([ActivityAction.AccountCreated, ActivityAction.SignInFailed]);
        recent[0].OccurredAt.ShouldBe(start.AddMinutes(2));
        recent[0].ActorId.ShouldBe(actor);
        recent[0].SubjectName.ShouldBe("zoe");
        recent[1].ActorId.ShouldBeNull();
    }
}

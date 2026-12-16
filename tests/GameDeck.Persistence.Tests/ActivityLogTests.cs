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

    [Fact]
    public async Task Lists_only_the_actions_asked_for()
    {
        await using var services = await TestServices.StartAsync();
        var log = services.Provider.GetRequiredService<IActivityLog>();
        var now = services.Time.GetUtcNow();

        await log.RecordAsync(new ActivityEntry(now, ActivityAction.UpdateRequested, null, "lukas", "2026.12.17.1"), Cancellation);
        await log.RecordAsync(new ActivityEntry(now, ActivityAction.SignedIn, null, "anna"), Cancellation);
        await log.RecordAsync(new ActivityEntry(now, ActivityAction.UpdateInstalled, null, "Updater", "2026.12.17.1"), Cancellation);
        await log.RecordAsync(new ActivityEntry(now, ActivityAction.ServerStarted, null, "anna", "Valheim"), Cancellation);

        var updates = await log.ListRecentAsync(5, [ActivityAction.UpdateRequested, ActivityAction.UpdateInstalled], Cancellation);

        updates.Select(entry => entry.Action).ShouldBe([ActivityAction.UpdateInstalled, ActivityAction.UpdateRequested]);
        (await log.ListRecentAsync(1, [ActivityAction.UpdateRequested], Cancellation)).ShouldHaveSingleItem().SubjectName.ShouldBe("2026.12.17.1");
        (await log.ListRecentAsync(5, [], Cancellation)).ShouldBeEmpty();
    }
}

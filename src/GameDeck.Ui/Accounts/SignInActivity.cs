using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;

namespace GameDeck.Ui.Accounts;

/// <summary>Records sign-in attempts in the activity log.</summary>
internal sealed class SignInActivity(IActivityLog activity, TimeProvider time)
{
    // Only as much of a typed name as is needed to recognise it.
    private const int MaxRecordedNameLength = 64;

    public Task SignedInAsync(User user) =>
        activity.RecordAsync(new ActivityEntry(time.GetUtcNow(), ActivityAction.SignedIn, user.UserId, user.UserName));

    /// <summary>A refused attempt; nobody is signed in, so the entered name is the subject.</summary>
    public Task RefusedAsync(ActivityAction action, string? enteredUserName, string? details = null)
    {
        var name = enteredUserName?.Trim();
        if (name?.Length > MaxRecordedNameLength)
        {
            name = name[..MaxRecordedNameLength];
        }

        return activity.RecordAsync(new ActivityEntry(time.GetUtcNow(), action, null, null, name, details));
    }
}

using GameDeck.Core.Accounts;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Activity;

/// <summary>Reading the activity log, which only the owner may do.</summary>
public sealed class ActivityHistory(UserManager<User> users, IActivityLog activity)
{
    public async Task<Result<IReadOnlyList<ActivityEntry>>> ListRecentAsync(
        Actor actor,
        int count,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var user = actor.UserId is { } id ? await users.FindByIdAsync(id.ToString()) : null;
        if (user is not { IsOwner: true, IsDisabled: false })
        {
            return AccountErrors.NotAllowed;
        }

        return Result.Success(await activity.ListRecentAsync(count, cancellationToken));
    }
}

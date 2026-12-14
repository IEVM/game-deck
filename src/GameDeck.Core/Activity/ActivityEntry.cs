using GameDeck.Core.Accounts;

namespace GameDeck.Core.Activity;

/// <summary>
/// One line of the activity log: who did what, to what, and when. Names are copied in,
/// so the line still reads correctly after a user is renamed or removed.
/// </summary>
public sealed class ActivityEntry
{
    public ActivityEntry(
        DateTimeOffset occurredAt,
        ActivityAction action,
        UserId? actorId,
        string? actorName,
        string? subjectName = null,
        string? details = null)
    {
        OccurredAt = occurredAt;
        Action = action;
        ActorId = actorId;
        ActorName = actorName;
        SubjectName = subjectName;
        Details = details;
    }

    /// <summary>Numbered in the order entries were recorded, which is the order they are listed in.</summary>
    public long Id { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public ActivityAction Action { get; private set; }

    /// <summary>The user who acted; null for the panel itself or someone not signed in.</summary>
    public UserId? ActorId { get; private set; }

    /// <summary>The acting user's or system part's name; null for someone not signed in.</summary>
    public string? ActorName { get; private set; }

    /// <summary>What was acted on, such as the account that was disabled.</summary>
    public string? SubjectName { get; private set; }

    public string? Details { get; private set; }
}

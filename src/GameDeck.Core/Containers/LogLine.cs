namespace GameDeck.Core.Containers;

/// <summary>A line a container wrote, and when.</summary>
public sealed record LogLine(DateTimeOffset At, string Text);

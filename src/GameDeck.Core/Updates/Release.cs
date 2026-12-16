namespace GameDeck.Core.Updates;

/// <summary>A published release: its number, the page that lists its changes, and when it came out.</summary>
public sealed record Release(ReleaseVersion Version, Uri Page, DateTimeOffset PublishedAt);

namespace GameDeck.Core.Servers;

/// <summary>An operation on a server that is running, or the last one, if it failed.</summary>
/// <param name="Operation">What was asked for.</param>
/// <param name="RequestedBy">The user name of who asked.</param>
/// <param name="StartedAt">When it began.</param>
/// <param name="Failure">Why it failed; null while it runs.</param>
public sealed record ServerOperationStatus(
    ServerOperation Operation,
    string RequestedBy,
    DateTimeOffset StartedAt,
    Error? Failure = null)
{
    public bool IsRunning => Failure is null;
}

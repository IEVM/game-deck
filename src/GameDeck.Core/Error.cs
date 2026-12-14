namespace GameDeck.Core;

/// <summary>
/// An expected reason why an operation did not happen, such as a missing permission.
/// Faults (a lost database, a bug) are exceptions instead.
/// </summary>
/// <param name="Code">A stable identifier for code and tests, such as <c>accounts.not-allowed</c>.</param>
/// <param name="Message">A sentence for the person who asked, saying what happened and what to do.</param>
public sealed record Error(string Code, string Message);

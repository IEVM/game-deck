using GameDeck.Core.Servers;

namespace GameDeck.Core.Combinations;

/// <summary>
/// A quick combination: servers the owner groups to run together, such as "Weekend", and
/// switches to in one go, which stops every other server first. One without servers stops
/// them all.
/// </summary>
/// <param name="Id">Its ID.</param>
/// <param name="Name">What people call it. Unique, ignoring case.</param>
/// <param name="Servers">The servers in it, in no particular order.</param>
public sealed record Combination(CombinationId Id, string Name, IReadOnlySet<ServerId> Servers)
{
    public const int MaxNameLength = 64;
}

using GameDeck.Core.Servers;

namespace GameDeck.Core.Combinations;

/// <summary>What switching to a combination would do, as it stands now.</summary>
/// <param name="Combination">The combination.</param>
/// <param name="ToStop">The servers it stops: every other one that runs.</param>
/// <param name="ToStart">Its servers that do not run yet.</param>
/// <param name="Needed">What all its servers are planned to use.</param>
/// <param name="Available">The RAM left for servers once the baseline and the reserve are kept back.</param>
public sealed record CombinationSwitch(
    Combination Combination,
    IReadOnlyList<ServerSummary> ToStop,
    IReadOnlyList<ServerSummary> ToStart,
    MemorySize Needed,
    MemorySize Available)
{
    /// <summary>Whether its servers fit in the RAM once every other server has stopped.</summary>
    public bool Fits => Needed <= Available;

    /// <summary>Whether it would stop or start anything at all.</summary>
    public bool ChangesAnything => ToStop.Count > 0 || ToStart.Count > 0;
}

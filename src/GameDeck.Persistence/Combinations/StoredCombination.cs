using GameDeck.Core.Combinations;
using GameDeck.Core.Servers;

namespace GameDeck.Persistence.Combinations;

/// <summary>A quick combination, with a row for each of its servers.</summary>
internal sealed class StoredCombination(CombinationId id, string name)
{
    public CombinationId Id { get; private set; } = id;

    public string Name { get; set; } = name;

    public List<StoredCombinationServer> Servers { get; } = [];

    public static StoredCombination From(Combination combination)
    {
        var stored = new StoredCombination(combination.Id, combination.Name);
        stored.Servers.AddRange(combination.Servers.Select(server => new StoredCombinationServer(combination.Id, server)));
        return stored;
    }

    public Combination ToCombination() => new(Id, Name, Servers.Select(server => server.ServerId).ToHashSet());
}

/// <summary>One server of a quick combination.</summary>
internal sealed class StoredCombinationServer(CombinationId combinationId, ServerId serverId)
{
    public CombinationId CombinationId { get; private set; } = combinationId;

    public ServerId ServerId { get; private set; } = serverId;
}

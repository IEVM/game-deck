namespace GameDeck.Core.Combinations;

/// <summary>Identifies a quick combination.</summary>
public readonly record struct CombinationId(Guid Value)
{
    /// <summary>A new ID. Version 7, so IDs sort in the order combinations were added.</summary>
    public static CombinationId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}

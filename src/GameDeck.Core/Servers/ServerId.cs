namespace GameDeck.Core.Servers;

/// <summary>Identifies a server, so a server's ID cannot be mixed up with another ID by accident.</summary>
public readonly record struct ServerId(Guid Value)
{
    /// <summary>A new ID. Version 7, so IDs sort in the order servers were added.</summary>
    public static ServerId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}

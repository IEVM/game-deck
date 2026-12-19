namespace GameDeck.Infrastructure.GameData;

/// <summary>Where the game servers' data is; the <c>GameData</c> section of the settings.</summary>
public sealed class GameDataOptions
{
    public const string Section = "GameData";

    /// <summary>
    /// The host's folder with every server's data, as mounted into the panel, as a full
    /// path. Unset, the panel cannot use the servers' data folders.
    /// </summary>
    public string? Directory { get; set; }
}

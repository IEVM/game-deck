namespace GameDeck.Infrastructure.Updates;

/// <summary>How the panel reaches the updater; the <c>Updater</c> section of the settings.</summary>
public sealed class UpdaterOptions
{
    public const string Section = "Updater";

    /// <summary>
    /// The folder the panel shares with the updater, <c>/updates</c> in compose.yaml. Leave
    /// it unset where the panel runs without the updater.
    /// </summary>
    public string? Directory { get; set; }
}

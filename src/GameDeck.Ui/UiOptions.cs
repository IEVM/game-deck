namespace GameDeck.Ui;

/// <summary>Settings a host passes to the user interface.</summary>
public sealed class UiOptions
{
    /// <summary>
    /// Text shown in a banner on every page, telling people which environment they
    /// are looking at. No banner is shown when this is null.
    /// </summary>
    public string? EnvironmentBanner { get; set; }
}

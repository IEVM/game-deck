namespace GameDeck.Core.Updates;

/// <summary>
/// The release this panel runs, or none for a build that is not a release, such as in
/// development. A service, so that tests can run as a release.
/// </summary>
public sealed record InstalledRelease(ReleaseVersion? Version)
{
    public static InstalledRelease Current { get; } =
        new(ReleaseVersion.TryParse(PanelVersion.Current, out var version) ? version : null);
}

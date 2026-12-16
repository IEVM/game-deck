namespace GameDeck.Core.Updates;

/// <summary>The newest release, next to the one the panel runs.</summary>
public sealed record ReleaseCheck(ReleaseVersion? Installed, Release Latest)
{
    /// <summary>Whether the newest release is newer than this panel; always for a build that is not a release.</summary>
    public bool IsNewer => Installed is null || Latest.Version > Installed;
}

namespace GameDeck.Infrastructure.Containers;

/// <summary>How the panel reaches Docker; the <c>Docker</c> section of the settings.</summary>
public sealed class DockerOptions
{
    public const string Section = "Docker";

    /// <summary>Docker's own socket on this machine, where the panel goes without an <see cref="Endpoint"/>.</summary>
    public static readonly Uri LocalSocket = new("unix:///var/run/docker.sock");

    /// <summary>
    /// Docker's API, such as <c>unix:///var/run/docker.sock</c> or a socket proxy's
    /// <c>tcp://docker-proxy:2375</c>. Leave it unset for <see cref="LocalSocket"/>.
    /// </summary>
    public Uri? Endpoint { get; set; }
}

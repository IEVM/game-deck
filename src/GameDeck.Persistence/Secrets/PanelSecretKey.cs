using Microsoft.Extensions.Options;

namespace GameDeck.Persistence.Secrets;

/// <summary>Where the panel's secret key is; the <c>Secrets</c> section of the settings.</summary>
public sealed class SecretKeyOptions
{
    public const string Section = "Secrets";

    /// <summary>
    /// The file with the secret key, as compose.yaml mounts it:
    /// <c>/run/secrets/secret-key</c>. Unset, as in development, the panel keeps its keys
    /// without encryption and keeps no backup secrets.
    /// </summary>
    public string? KeyFile { get; set; }
}

/// <summary>The panel's secret key, read once, if it has one.</summary>
public sealed class PanelSecretKey(IOptions<SecretKeyOptions> options)
{
    private readonly Lazy<SecretKey?> _key = new(() =>
        options.Value.KeyFile is { } file && SecretKey.TryRead(file, out var key) ? key : null);

    /// <summary>The key, or nothing if the panel runs without one.</summary>
    public SecretKey? Key => _key.Value;
}

using System.Globalization;
using System.Text;
using GameDeck.Core.Catalog;

namespace GameDeck.Core.GameData;

/// <summary>
/// Has a running game hold its world's files still, so the panel can back them up without
/// stopping it, as its manifest's <see cref="BackupManifest"/> says: for minecraft, it sends
/// save-off and save-all flush over RCON, and save-on once the backup is made. It reads
/// RCON's settings from the server's data folder each time, as the game may have changed
/// them, and reaches the server by its container's name on the network the two share.
/// </summary>
public sealed class WorldSaves(IGameFiles files, IRconClient rcon, TimeProvider time)
{
    /// <summary>The most characters a settings file may have.</summary>
    public const int MaxSettingsLength = 64 * 1024;

    /// <summary>How long it waits before it asks a second time to save again.</summary>
    public static TimeSpan RetryDelay { get; } = TimeSpan.FromSeconds(5);

    private static readonly string[] _hold = ["save-off", "save-all flush"];
    private static readonly string[] _release = ["save-on"];

    /// <summary>Has the game stop saving and save all it has; where to ask it to save again after, or why it could not.</summary>
    internal async Task<Result<RconAddress>> HoldAsync(string container, WorldSave save, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(save);

        var address = await AddressAsync(container, save, cancellationToken);
        if (!address.Succeeded)
        {
            return address.Error;
        }

        var sent = await rcon.SendAsync(address.Value, _hold, cancellationToken);
        return sent.Succeeded ? address.Value : sent.Error;
    }

    /// <summary>Has the game save again, asking a second time if the first fails.</summary>
    internal async Task<Result> ReleaseAsync(RconAddress address, CancellationToken cancellationToken)
    {
        var sent = await rcon.SendAsync(address, _release, cancellationToken);
        if (sent.Succeeded)
        {
            return Result.Success();
        }

        await Task.Delay(RetryDelay, time, cancellationToken);
        sent = await rcon.SendAsync(address, _release, cancellationToken);
        return sent.Succeeded ? Result.Success() : sent.Error;
    }

    private async Task<Result<RconAddress>> AddressAsync(string container, WorldSave save, CancellationToken cancellationToken)
    {
        var opened = await files.OpenFileAsync(save.Settings, cancellationToken);
        if (!opened.Succeeded)
        {
            return WorldSaveErrors.NoSettings(save.Settings);
        }

        Dictionary<string, string> settings;
        await using (var stream = opened.Value)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var buffer = new char[MaxSettingsLength + 1];
            var read = await reader.ReadBlockAsync(buffer, cancellationToken);
            if (read > MaxSettingsLength)
            {
                return WorldSaveErrors.TooLong(save.Settings);
            }

            settings = Properties(new string(buffer, 0, read));
        }

        var keys = save.Rcon;
        if (!settings.TryGetValue(keys.Enabled, out var enabled) || !string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase))
        {
            return WorldSaveErrors.Off(save.Settings, keys.Enabled);
        }

        if (!settings.TryGetValue(keys.Port, out var port)
            || !int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || number is < 1 or > 65535)
        {
            return WorldSaveErrors.NoPort(save.Settings, keys.Port);
        }

        return settings.TryGetValue(keys.Password, out var password) && password.Length > 0
            ? new RconAddress(container, number, password)
            : WorldSaveErrors.NoPassword(save.Settings, keys.Password);
    }

    /// <summary>
    /// The settings of a Java properties file, as Minecraft writes server.properties: a key,
    /// then = or :, then its value, one to a line. Lines starting with # or ! are comments,
    /// and a backslash escapes the character after it.
    /// </summary>
    internal static Dictionary<string, string> Properties(string text)
    {
        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').TrimStart();
            if (line.Length == 0 || line[0] is '#' or '!')
            {
                continue;
            }

            var separator = Separator(line);
            var key = Unescape(separator < 0 ? line : line[..separator]).Trim();
            var value = separator < 0 ? "" : Unescape(line[(separator + 1)..].TrimStart()).Trim();
            settings[key] = value;
        }

        return settings;
    }

    // The first = or : that no backslash escapes.
    private static int Separator(string line)
    {
        for (var index = 0; index < line.Length; index++)
        {
            if (line[index] == '\\')
            {
                index++;
            }
            else if (line[index] is '=' or ':')
            {
                return index;
            }
        }

        return -1;
    }

    private static string Unescape(string text)
    {
        if (!text.Contains('\\', StringComparison.Ordinal))
        {
            return text;
        }

        var unescaped = new StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] != '\\' || index == text.Length - 1)
            {
                unescaped.Append(text[index]);
                continue;
            }

            var next = text[++index];
            if (next == 'u' && index + 4 < text.Length
                && int.TryParse(text.AsSpan(index + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
            {
                unescaped.Append((char)code);
                index += 4;
                continue;
            }

            unescaped.Append(next switch
            {
                't' => '\t',
                'n' => '\n',
                'r' => '\r',
                'f' => '\f',
                _ => next,
            });
        }

        return unescaped.ToString();
    }
}

/// <summary>How to have a game hold its world still while it runs, for one server.</summary>
/// <param name="Settings">The file with RCON's settings, in the game data folder.</param>
/// <param name="Rcon">The keys in it, as the manifest names them.</param>
public sealed record WorldSave(string Settings, RconManifest Rcon);

/// <summary>Why the panel could not have a game hold its world still.</summary>
public static class WorldSaveErrors
{
    public static Error NoSettings(string file) => new(
        "world-saves.no-settings",
        $"There is no {file} to read RCON's settings from.");

    public static Error TooLong(string file) => new(
        "world-saves.too-long",
        $"{file} is longer than {MaxKilobytes} KiB, more than a settings file should be.");

    public static Error Off(string file, string key) => new(
        "world-saves.off",
        $"RCON is off: {key} in {file} is not true.");

    public static Error NoPort(string file, string key) => new(
        "world-saves.no-port",
        $"{key} in {file} is not a port.");

    public static Error NoPassword(string file, string key) => new(
        "world-saves.no-password",
        $"{key} in {file} is empty.");

    private static int MaxKilobytes => WorldSaves.MaxSettingsLength / 1024;
}

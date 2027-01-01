using System.Globalization;
using System.Text;
using GameDeck.Core.Catalog;

namespace GameDeck.Core.GameData;

/// <summary>
/// Reaches a game server over RCON with the settings in its data folder, as its manifest's
/// <see cref="RconManifest"/> names them. It reads them each time, as the game may have
/// changed them, and reaches the server by its container's name on the network the two
/// share.
/// </summary>
public sealed class GameRcon(IGameFiles files, IRconClient rcon)
{
    /// <summary>The most characters a settings file may have.</summary>
    public const int MaxSettingsLength = 64 * 1024;

    /// <summary>Sends the commands in turn, and gives each one's reply.</summary>
    internal Task<Result<IReadOnlyList<string>>> SendAsync(RconAddress address, IReadOnlyList<string> commands, CancellationToken cancellationToken) =>
        rcon.SendAsync(address, commands, cancellationToken);

    /// <summary>Where the server's RCON listens, with its password, as its settings file says; or why it cannot be reached.</summary>
    /// <param name="container">The server's container, whose name reaches it.</param>
    /// <param name="file">The settings file, in the game data folder.</param>
    /// <param name="keys">The keys in it, as the manifest names them.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    internal async Task<Result<RconAddress>> AddressAsync(string container, string file, RconManifest keys, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);

        var opened = await files.OpenFileAsync(file, cancellationToken);
        if (!opened.Succeeded)
        {
            return RconSettingsErrors.NoSettings(file);
        }

        Dictionary<string, string> settings;
        await using (var stream = opened.Value)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var buffer = new char[MaxSettingsLength + 1];
            var read = await reader.ReadBlockAsync(buffer, cancellationToken);
            if (read > MaxSettingsLength)
            {
                return RconSettingsErrors.TooLong(file);
            }

            settings = Properties(new string(buffer, 0, read));
        }

        if (!settings.TryGetValue(keys.Enabled, out var enabled) || !string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase))
        {
            return RconSettingsErrors.Off(file, keys.Enabled);
        }

        if (!settings.TryGetValue(keys.Port, out var port)
            || !int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || number is < 1 or > 65535)
        {
            return RconSettingsErrors.NoPort(file, keys.Port);
        }

        return settings.TryGetValue(keys.Password, out var password) && password.Length > 0
            ? new RconAddress(container, number, password)
            : RconSettingsErrors.NoPassword(file, keys.Password);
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

/// <summary>Why the panel could not reach a game over RCON with the settings in its data folder.</summary>
public static class RconSettingsErrors
{
    public static Error NoSettings(string file) => new(
        "rcon-settings.no-settings",
        $"There is no {file} to read RCON's settings from.");

    public static Error TooLong(string file) => new(
        "rcon-settings.too-long",
        $"{file} is longer than {MaxKilobytes} KiB, more than a settings file should be.");

    public static Error Off(string file, string key) => new(
        "rcon-settings.off",
        $"RCON is off: {key} in {file} is not true.");

    public static Error NoPort(string file, string key) => new(
        "rcon-settings.no-port",
        $"{key} in {file} is not a port.");

    public static Error NoPassword(string file, string key) => new(
        "rcon-settings.no-password",
        $"{key} in {file} is empty.");

    private static int MaxKilobytes => GameRcon.MaxSettingsLength / 1024;
}

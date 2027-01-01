using System.Text.Json;
using System.Text.RegularExpressions;

namespace GameDeck.Core.GameData;

/// <summary>
/// Minecraft's whitelist as the panel reads it: the lines its log has for a player it
/// turned away, and whitelist.json, which names those it lets in.
/// </summary>
internal static partial class MinecraftWhitelist
{
    /// <summary>The file, in the server's data folder, that names the players it lets in.</summary>
    public const string File = "whitelist.json";

    /// <summary>A Minecraft player's name, as the game allows it.</summary>
    public const string NamePattern = "^[A-Za-z0-9_]{1,16}$";

    /// <summary>
    /// The player the line says was turned away, or null. Each try writes one line that the
    /// player lost connection: in newer versions with the name, in older ones with the
    /// player's whole profile. Paper spells it whitelisted. The message has to follow the line's time and
    /// thread, so a player cannot add one by saying it in the chat.
    /// </summary>
    public static string? TurnedAway(string line) =>
        TurnedAwayLine().Match(line) is { Success: true } match ? match.Groups["name"].Value : null;

    /// <summary>The names whitelist.json lets in; none if it holds no list of players.</summary>
    public static IReadOnlyList<string> Names(ReadOnlySpan<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json.ToArray());
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return [.. document.RootElement.EnumerateArray()
                .Where(player => player.ValueKind == JsonValueKind.Object)
                .Select(player => player.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null)
                .OfType<string>()];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static bool IsName(string name) => PlayerName().IsMatch(name);

    [GeneratedRegex(
        @"^(?:\[[^\]]*\]:?\s*)*(?:[\w.]*GameProfile[^\[]*\[[^\]]*?\bname=(?<name>[A-Za-z0-9_]{1,16})(?:,[^\]]*)?\]|(?<name>[A-Za-z0-9_]{1,16})) \(/[^)]*\) lost connection: You are not white-?listed on this server!",
        RegexOptions.CultureInvariant)]
    private static partial Regex TurnedAwayLine();

    [GeneratedRegex(NamePattern, RegexOptions.CultureInvariant)]
    private static partial Regex PlayerName();
}

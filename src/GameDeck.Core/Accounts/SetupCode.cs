using System.Security.Cryptography;
using System.Text;

namespace GameDeck.Core.Accounts;

/// <summary>
/// Proves that whoever creates the owner account can read the panel's log, so nobody
/// else on the network can claim a freshly installed panel. Made once per start.
/// </summary>
public sealed class SetupCode
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public SetupCode()
    {
        // 15 characters from 32: 75 bits, in groups of five to make copying easier.
        var characters = RandomNumberGenerator.GetString(Alphabet, 15);
        Value = string.Join('-', characters.Chunk(5).Select(group => new string(group)));
    }

    public string Value { get; }

    public bool Matches(string? candidate)
    {
        if (candidate is null)
        {
            return false;
        }

        var normalized = candidate.Trim().ToUpperInvariant();
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(normalized),
            Encoding.ASCII.GetBytes(Value));
    }
}

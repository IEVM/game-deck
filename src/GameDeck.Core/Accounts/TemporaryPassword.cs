using System.Security.Cryptography;

namespace GameDeck.Core.Accounts;

/// <summary>
/// A password the owner passes on to a user, who has to replace it when signing in.
/// </summary>
public sealed record TemporaryPassword(string UserName, string Password)
{
    // No characters that are easily confused when read out or copied by hand (0/O, 1/l/I).
    private const string Alphabet = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int Length = 16;

    public static TemporaryPassword For(string userName) =>
        new(userName, RandomNumberGenerator.GetString(Alphabet, Length));

    // The password must not end up in logs through the generated ToString.
    public override string ToString() => $"TemporaryPassword {{ UserName = {UserName} }}";
}

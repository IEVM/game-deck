using System.Security.Cryptography;

namespace GameDeck.Core.Backups;

/// <summary>
/// The panel's backup password, which encrypts every backup. The owner keeps a copy: with
/// it, the backups can be read without the panel, as by a new installation.
/// </summary>
public static class BackupPassword
{
    /// <summary>The longest password the panel takes from the owner.</summary>
    public const int MaxLength = 1024;

    // No characters that are easily confused when read out or copied by hand (0/O, 1/l/I).
    private const string Alphabet = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int Groups = 6;
    private const int GroupLength = 5;

    /// <summary>
    /// A new password: six groups of five characters, such as <c>Hk3vq-9xZmt-…</c>, over 170
    /// random bits, which is more than guessing can get through.
    /// </summary>
    public static string Generate() =>
        string.Join('-', Enumerable.Range(0, Groups).Select(_ => RandomNumberGenerator.GetString(Alphabet, GroupLength)));

    /// <summary>Whether the panel takes the password from the owner: anything not empty, up to <see cref="MaxLength"/> characters.</summary>
    public static bool IsAcceptable(string password) =>
        !string.IsNullOrEmpty(password) && password.Length <= MaxLength;
}

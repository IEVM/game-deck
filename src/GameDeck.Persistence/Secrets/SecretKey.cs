using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace GameDeck.Persistence.Secrets;

/// <summary>
/// The panel's secret key: 32 random bytes, in base64, in a file of its own that install.sh
/// makes in GameDeck's folder, readable only by the user the panel runs as, and outside the
/// panel's data. What it encrypts can be read only with it, so neither the database nor a
/// copy of the panel's data gives away the secrets kept there. Each purpose encrypts with a
/// key of its own, derived from this one.
/// </summary>
public sealed class SecretKey
{
    /// <summary>How many bytes the key holds.</summary>
    public const int Length = 32;

    private const int NonceLength = 12;
    private const int TagLength = 16;

    private readonly byte[] _key;

    private SecretKey(byte[] key) => _key = key;

    /// <summary>Reads the key from its file; nothing if the file is not there or does not hold one.</summary>
    public static bool TryRead(string path, [NotNullWhen(true)] out SecretKey? key)
    {
        try
        {
            var bytes = Convert.FromBase64String(File.ReadAllText(path).Trim());
            key = bytes.Length == Length ? new SecretKey(bytes) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException)
        {
            key = null;
        }

        return key is not null;
    }

    /// <summary>A new key, as install.sh makes one, for tests.</summary>
    public static string Generate() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(Length));

    /// <summary>Encrypts and seals the bytes for one purpose: a nonce, the encrypted bytes and the tag that proves them unchanged.</summary>
    public byte[] Encrypt(ReadOnlySpan<byte> plaintext, string purpose)
    {
        var sealedBytes = new byte[NonceLength + plaintext.Length + TagLength];
        var nonce = sealedBytes.AsSpan(0, NonceLength);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(KeyFor(purpose), TagLength);
        aes.Encrypt(nonce, plaintext, sealedBytes.AsSpan(NonceLength, plaintext.Length), sealedBytes.AsSpan(NonceLength + plaintext.Length));
        return sealedBytes;
    }

    /// <summary>The bytes sealed for this purpose with this key; nothing if they were not, or were changed since.</summary>
    public byte[]? Decrypt(ReadOnlySpan<byte> sealedBytes, string purpose)
    {
        if (sealedBytes.Length < NonceLength + TagLength)
        {
            return null;
        }

        var plaintext = new byte[sealedBytes.Length - NonceLength - TagLength];
        using var aes = new AesGcm(KeyFor(purpose), TagLength);
        try
        {
            aes.Decrypt(sealedBytes[..NonceLength], sealedBytes[NonceLength..^TagLength], sealedBytes[^TagLength..], plaintext);
            return plaintext;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }

    private byte[] KeyFor(string purpose) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, _key, Length, salt: [], info: Encoding.UTF8.GetBytes($"GameDeck: {purpose}"));
}

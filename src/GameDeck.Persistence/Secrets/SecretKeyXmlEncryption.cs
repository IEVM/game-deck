using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Secrets;

/// <summary>
/// Encrypts Data Protection's keys with the panel's secret key before they are stored, so
/// the database alone cannot sign anyone in or read what the keys protect.
/// </summary>
public sealed class SecretKeyXmlEncryptor(SecretKey key) : IXmlEncryptor
{
    /// <summary>What the secret key encrypts here, which gives it a key of its own.</summary>
    public const string Purpose = "Data Protection keys";

    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        ArgumentNullException.ThrowIfNull(plaintextElement);

        var plaintext = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        var element = new XElement(
            "encryptedKey",
            new XComment(" Encrypted with the panel's secret key, see docs/security.md. "),
            new XElement("value", Convert.ToBase64String(key.Encrypt(plaintext, Purpose))));
        return new EncryptedXmlInfo(element, typeof(SecretKeyXmlDecryptor));
    }
}

/// <summary>
/// Reads a key <see cref="SecretKeyXmlEncryptor"/> stored. Data Protection makes it by the
/// name stored with each key, so it keeps its name and namespace.
/// </summary>
public sealed class SecretKeyXmlDecryptor(IServiceProvider services) : IXmlDecryptor
{
    public XElement Decrypt(XElement encryptedElement)
    {
        ArgumentNullException.ThrowIfNull(encryptedElement);

        var key = services.GetRequiredService<PanelSecretKey>().Key
            ?? throw new CryptographicException("This key was encrypted with the panel's secret key, which the panel does not have now.");
        var value = (string?)encryptedElement.Element("value")
            ?? throw new CryptographicException("This encrypted key has no value.");
        var plaintext = key.Decrypt(Convert.FromBase64String(value), SecretKeyXmlEncryptor.Purpose)
            ?? throw new CryptographicException("This key was encrypted with another secret key than the panel's, or was changed since.");
        return XElement.Parse(Encoding.UTF8.GetString(plaintext));
    }
}

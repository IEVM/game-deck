using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using GameDeck.Persistence.Secrets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GameDeck.Persistence.Tests;

public sealed class SecretKeyTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("gamedeck-secret-key-tests-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void Reads_back_only_what_it_sealed_for_the_same_purpose()
    {
        var key = Key(SecretKey.Generate());
        var secret = Encoding.UTF8.GetBytes("K005secret");

        var sealedBytes = key.Encrypt(secret, "backup destinations");

        key.Decrypt(sealedBytes, "backup destinations").ShouldBe(secret);
        key.Decrypt(sealedBytes, "something else").ShouldBeNull();
        Key(SecretKey.Generate()).Decrypt(sealedBytes, "backup destinations").ShouldBeNull();
        sealedBytes[^1] ^= 1;
        key.Decrypt(sealedBytes, "backup destinations").ShouldBeNull();
        key.Decrypt([1, 2, 3], "backup destinations").ShouldBeNull();
    }

    [Fact]
    public void Seals_the_same_secret_differently_each_time()
    {
        var key = Key(SecretKey.Generate());

        key.Encrypt("same"u8, "purpose").ShouldNotBe(key.Encrypt("same"u8, "purpose"));
    }

    [Theory]
    [InlineData("not base64!")]
    [InlineData("c2hvcnQ=")]
    [InlineData("")]
    public void Takes_only_a_file_with_32_bytes_in_base64(string content)
    {
        var file = Path.Combine(_folder.FullName, "secret-key");
        File.WriteAllText(file, content);

        SecretKey.TryRead(file, out _).ShouldBeFalse();
        SecretKey.TryRead(Path.Combine(_folder.FullName, "missing"), out _).ShouldBeFalse();
    }

    [Fact]
    public void Encrypts_Data_Protections_keys_so_only_the_same_key_reads_them()
    {
        var text = SecretKey.Generate();
        var element = new XElement("masterKey", new XElement("value", "the key's secret"));

        var encrypted = new SecretKeyXmlEncryptor(Key(text)).Encrypt(element);

        encrypted.DecryptorType.ShouldBe(typeof(SecretKeyXmlDecryptor));
        encrypted.EncryptedElement.ToString().ShouldNotContain("the key's secret");
        Decryptor(text).Decrypt(encrypted.EncryptedElement).ToString().ShouldBe(element.ToString());
        Should.Throw<CryptographicException>(() => Decryptor(SecretKey.Generate()).Decrypt(encrypted.EncryptedElement));
        Should.Throw<CryptographicException>(() => Decryptor(null).Decrypt(encrypted.EncryptedElement));
    }

    private SecretKey Key(string text)
    {
        var file = Path.Combine(_folder.FullName, $"key-{Guid.NewGuid():N}");
        File.WriteAllText(file, text + "\n");
        SecretKey.TryRead(file, out var key).ShouldBeTrue();
        return key!;
    }

    // As Data Protection makes it, with the panel's services.
    private SecretKeyXmlDecryptor Decryptor(string? text)
    {
        string? file = null;
        if (text is not null)
        {
            file = Path.Combine(_folder.FullName, $"key-{Guid.NewGuid():N}");
            File.WriteAllText(file, text);
        }

        var services = new ServiceCollection()
            .AddSingleton(Options.Create(new SecretKeyOptions { KeyFile = file }))
            .AddSingleton<PanelSecretKey>()
            .BuildServiceProvider();
        return new SecretKeyXmlDecryptor(services);
    }
}

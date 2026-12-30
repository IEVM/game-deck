using GameDeck.Persistence.Secrets;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Testing;

/// <summary>
/// A secret key in a file of its own, as install.sh makes one, for services that keep
/// secrets: <c>TestServices.StartAsync(key.AddTo)</c>. Disposing it deletes the file.
/// </summary>
public sealed class TestSecretKey : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("gamedeck-test-secret-key-");

    public TestSecretKey()
    {
        File = Path.Combine(_folder.FullName, "secret-key");
        System.IO.File.WriteAllText(File, SecretKey.Generate());
    }

    /// <summary>The key file.</summary>
    public string File { get; }

    /// <summary>Has the services read the key from <see cref="File"/>.</summary>
    public void AddTo(IServiceCollection services) =>
        services.Configure<SecretKeyOptions>(options => options.KeyFile = File);

    public void Dispose() => _folder.Delete(recursive: true);
}

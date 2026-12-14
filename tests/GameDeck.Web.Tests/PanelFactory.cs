using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GameDeck.Web.Tests;

/// <summary>The production host on a fresh database in its own temporary folder.</summary>
public sealed class PanelFactory : WebApplicationFactory<Program>
{
    private readonly DirectoryInfo _dataDirectory = Directory.CreateTempSubdirectory("gamedeck-web-tests-");

    public DirectoryInfo DataDirectory => _dataDirectory;

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("DataDirectory", _dataDirectory.FullName);

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _dataDirectory.Delete(recursive: true);
    }
}

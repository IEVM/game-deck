using System.IO.Compression;
using System.Net;
using GameDeck.Core;
using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Backups;
using GameDeck.Simulation.Catalog;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using GameDeck.Ui.GameData;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Web.Tests;

/// <summary>
/// The download endpoint in the real host: a signed-in browser posts the World… dialog's
/// form for a backup of the sample Minecraft, kept in a folder of the backups folder.
/// </summary>
public sealed class BackupDownloadEndpointTests : IAsyncLifetime
{
    private const string World = "minecraft/data/world";
    private const string Password = "the backup password the owner kept";

    private static FolderBackupLocation Ssd { get; } = new("gamedeck");

    // Whole seconds, as a backup keeps the time.
    private static DateTimeOffset BackedUp { get; } = new(2026, 12, 13, 9, 0, 0, TimeSpan.Zero);

    private readonly PanelFactory _panel = new();
    private string _ownerKey = null!;
    private Actor _owner = null!;
    private ServerSummary _server = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _ownerKey = await _panel.CreateOwnerAsync();
        _owner = Actor.ForUser((await _panel.FindUserAsync(PanelFactory.OwnerName)).UserId);
        await TestCatalog.UseCatalogAsync(_panel.Services, SampleCatalog.Manifests());
        var files = _panel.Services.GetRequiredService<SimulatedGameFiles>();
        files.AddFile($"{World}/level.dat", 10);
        files.AddFile($"{World}/region/r.0.0.mca", 20);
        _server = await AdoptAsync();

        await using var scope = _panel.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<BackupDestinations>().AddAsync(_owner, "Second SSD", Ssd, Password, Cancellation)).Succeeded.ShouldBeTrue();
        var made = await _panel.Services.GetRequiredService<SimulatedBackupStore>().BackUpAsync(
            new BackupRepository(Ssd, Password),
            new BackupRequest(_server.Id, World, BackupReason.ByHand, BackedUp),
            Cancellation);
        made.Succeeded.ShouldBeTrue(made.Error?.Message);
    }

    public async ValueTask DisposeAsync() => await _panel.DisposeAsync();

    [Fact]
    public async Task Sends_the_owner_a_zip_of_the_backup()
    {
        var browser = await _panel.SignInAsOwnerAsync(_ownerKey, Cancellation);

        using var response = await DownloadAsync(browser, await PanelFactory.FormTokenAsync(browser, Cancellation));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/zip");
        response.Content.Headers.ContentDisposition.ShouldNotBeNull().FileName.ShouldBe("minecraft-20261213-090000.zip");
        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync(Cancellation), ZipArchiveMode.Read);
        zip.Entries.ToDictionary(entry => entry.FullName, entry => entry.Length).ShouldBe(new Dictionary<string, long>
        {
            ["level.dat"] = 10,
            ["region/r.0.0.mca"] = 20,
        });
        await Eventually.TrueAsync(async () =>
            (await _panel.Services.GetRequiredService<IActivityLog>().ListRecentAsync(1, Cancellation))[0].Action == ActivityAction.BackupDownloaded);
    }

    [Fact]
    public async Task Refuses_a_download_without_the_pages_token()
    {
        var browser = await _panel.SignInAsOwnerAsync(_ownerKey, Cancellation);

        using var response = await DownloadAsync(browser, token: null);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe("The download came without the page's form token. Reload the page and try again.");
    }

    [Fact]
    public async Task Refuses_a_friend_who_may_not_touch_the_servers_files()
    {
        var friend = await _panel.SignInAsNewFriendAsync("anna", "anna's own long password", Cancellation);
        await GrantAsync("anna", ServerPermissions.All & ~ServerPermissions.Files);

        using var response = await DownloadAsync(friend, await PanelFactory.FormTokenAsync(friend, Cancellation));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe(WorldRestoreErrors.NotAllowed("Minecraft").Message);
    }

    [Fact]
    public async Task Says_when_there_is_no_such_backup()
    {
        var browser = await _panel.SignInAsOwnerAsync(_ownerKey, Cancellation);

        using var response = await DownloadAsync(browser, await PanelFactory.FormTokenAsync(browser, Cancellation), BackedUp.AddSeconds(1));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe(WorldBackupErrors.NoBackup.Message);
    }

    [Fact]
    public async Task Tells_the_owner_why_no_destination_gave_the_backup()
    {
        _panel.Services.GetRequiredService<SimulatedBackupStore>().Damage(Ssd);
        var browser = await _panel.SignInAsOwnerAsync(_ownerKey, Cancellation);

        using var response = await DownloadAsync(browser, await PanelFactory.FormTokenAsync(browser, Cancellation));

        response.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        (await response.Content.ReadAsStringAsync(Cancellation)).ShouldBe(
            $"Could not get the backup. From Second SSD: {BackupErrors.NotRestored(Ssd, "its data is damaged.").Message}");
    }

    [Fact]
    public async Task Sends_someone_who_is_not_signed_in_to_sign_in()
    {
        var browser = new Browser(_panel.CreateClientWithoutRedirects());

        using var response = await DownloadAsync(browser, token: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/sign-in");
    }

    private async Task<HttpResponseMessage> DownloadAsync(Browser browser, string? token, DateTimeOffset? at = null)
    {
        var form = new Dictionary<string, string>();
        if (token is not null)
        {
            form["__RequestVerificationToken"] = token;
        }

        using var content = new FormUrlEncodedContent(form);
        return await browser.Client.PostAsync(new Uri(BackupDownloadEndpoint.Path(_server.Id, at ?? BackedUp), UriKind.Relative), content, Cancellation);
    }

    private async Task GrantAsync(string userName, ServerPermissions permissions)
    {
        var friend = await _panel.FindUserAsync(userName);
        await using var scope = _panel.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(_owner, friend.UserId, _server.Id, permissions, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task<ServerSummary> AdoptAsync()
    {
        _panel.Services.GetRequiredService<SimulatedContainerRuntime>()
            .Add(new SimulatedContainer("minecraft", "itzg/minecraft-server") { State = ContainerState.Running });
        await Eventually.TrueAsync(() => _panel.Services.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("minecraft"));

        await using var scope = _panel.Services.CreateAsyncScope();
        var server = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, "Minecraft", "minecraft", Cancellation)).Value;
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(_owner, server.Id, "minecraft", "minecraft/data", Cancellation)).Succeeded.ShouldBeTrue();
        return server;
    }
}

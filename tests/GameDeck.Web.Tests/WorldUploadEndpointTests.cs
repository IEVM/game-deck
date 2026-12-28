using System.IO.Compression;
using System.Net;
using GameDeck.Core;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Catalog;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using GameDeck.Ui.GameData;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Web.Tests;

/// <summary>
/// The upload endpoint in the real host: a signed-in browser posts a zip of a world for
/// the sample Minecraft, whose world is in minecraft/data/world.
/// </summary>
public sealed class WorldUploadEndpointTests : IAsyncLifetime
{
    private const string World = "minecraft/data/world";
    private const string FriendPassword = "anna's own long password";

    private readonly PanelFactory _panel = new();
    private string _ownerKey = null!;
    private Actor _owner = null!;
    private ServerSummary _server = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedGameFiles Files => _panel.Services.GetRequiredService<SimulatedGameFiles>();

    public async ValueTask InitializeAsync()
    {
        _ownerKey = await _panel.CreateOwnerAsync();
        _owner = Actor.ForUser((await _panel.FindUserAsync(PanelFactory.OwnerName)).UserId);
        await TestCatalog.UseCatalogAsync(_panel.Services, SampleCatalog.Manifests());
        Files.AddFile($"{World}/level.dat", 5);
        _server = await AdoptAsync();
    }

    public async ValueTask DisposeAsync() => await _panel.DisposeAsync();

    [Fact]
    public async Task Takes_a_zip_from_the_owner_and_puts_its_world_in_place()
    {
        var browser = await SignInAsOwnerAsync();

        using var response = await UploadAsync(browser, await TokenAsync(browser), Zip(("world/level.dat", 10), ("world/region/r.0.0.mca", 20)));

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        await Eventually.TrueAsync(() => _panel.Services.GetRequiredService<ServerOperations>().Find(_server.Id) is null);
        (await Files.MeasureAsync(World, Cancellation)).ShouldBe(30);
    }

    [Fact]
    public async Task Refuses_an_upload_without_the_pages_token()
    {
        var browser = await SignInAsOwnerAsync();

        using var response = await UploadAsync(browser, token: null, Zip(("world/level.dat", 10)));

        await ShouldBeRefusedAsync(response, HttpStatusCode.BadRequest, "The upload came without the page's form token. Reload the page and try again.");
    }

    [Fact]
    public async Task Refuses_a_token_that_is_not_the_pages()
    {
        var browser = await SignInAsOwnerAsync();

        using var response = await UploadAsync(browser, "not-the-token", Zip(("world/level.dat", 10)));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Files.MeasureAsync(World, Cancellation)).ShouldBe(5);
    }

    [Fact]
    public async Task Refuses_a_zip_larger_than_the_limit_before_reading_it()
    {
        var browser = await SignInAsOwnerAsync();
        var most = WorldUploadLimits.Default.MostBytes;

        // The body is shorter than it says, which only matters if the panel reads it.
        using var response = await UploadAsync(browser, await TokenAsync(browser), Zip(("world/level.dat", 10)), claimedLength: most + 1);

        await ShouldBeRefusedAsync(response, HttpStatusCode.RequestEntityTooLarge, WorldUploadErrors.TooLarge(most).Message);
    }

    [Fact]
    public async Task Refuses_a_friend_who_may_not_touch_the_servers_files()
    {
        var friend = await SignInAsFriendAsync(ServerPermissions.All & ~ServerPermissions.Files);

        using var response = await UploadAsync(friend, await TokenAsync(friend), Zip(("world/level.dat", 10)));

        await ShouldBeRefusedAsync(response, HttpStatusCode.Forbidden, WorldRestoreErrors.NotAllowed("Minecraft").Message);
    }

    [Fact]
    public async Task Refuses_a_server_that_is_not_there()
    {
        var browser = await SignInAsOwnerAsync();

        using var response = await UploadAsync(browser, await TokenAsync(browser), Zip(("world/level.dat", 10)), new ServerId(Guid.NewGuid()));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadFromJsonAsync<Refusal>(Cancellation)).ShouldNotBeNull().Message.ShouldBe(ServerErrors.NotFound.Message);
    }

    [Fact]
    public async Task Sends_someone_who_is_not_signed_in_to_sign_in()
    {
        var browser = new Browser(_panel.CreateClientWithoutRedirects());

        using var response = await UploadAsync(browser, token: null, Zip(("world/level.dat", 10)));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe("/account/sign-in");
        (await Files.MeasureAsync(World, Cancellation)).ShouldBe(5);
    }

    private async Task ShouldBeRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string message)
    {
        response.StatusCode.ShouldBe(status);
        (await response.Content.ReadFromJsonAsync<Refusal>(Cancellation)).ShouldNotBeNull().Message.ShouldBe(message);
        _panel.Services.GetRequiredService<ServerOperations>().Find(_server.Id).ShouldBeNull();
        (await Files.MeasureAsync(World, Cancellation)).ShouldBe(5);
    }

    private async Task<HttpResponseMessage> UploadAsync(Browser browser, string? token, byte[] zip, ServerId? server = null, long? claimedLength = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(WorldUploadEndpoint.Path(server ?? _server.Id), UriKind.Relative))
        {
            Content = new ByteArrayContent(zip),
        };
        request.Content.Headers.ContentLength = claimedLength ?? zip.Length;
        if (token is not null)
        {
            request.Headers.Add(WorldUploadEndpoint.TokenHeader, token);
        }

        return await browser.Client.SendAsync(request, Cancellation);
    }

    /// <summary>The form token every signed-in page carries, in its sign-out form.</summary>
    private static async Task<string> TokenAsync(Browser browser)
    {
        var page = await browser.OpenAsync("/", Cancellation);
        return page.Document.QuerySelector("input[name=__RequestVerificationToken]").ShouldNotBeNull().GetAttribute("value").ShouldNotBeNull();
    }

    private async Task<Browser> SignInAsOwnerAsync()
    {
        var browser = _panel.CreateBrowser();
        var signIn = await browser.OpenAsync("/account/sign-in", Cancellation);
        var code = await browser.SubmitAsync(signIn, "sign-in", new Dictionary<string, string>
        {
            ["Input.UserName"] = PanelFactory.OwnerName,
            ["Input.Password"] = PanelFactory.OwnerPassword,
        }, Cancellation);
        var signedIn = await browser.SubmitAsync(code, "sign-in-two-factor", new Dictionary<string, string>
        {
            ["Input.Code"] = Totp.Compute(_ownerKey, DateTimeOffset.UtcNow),
        }, Cancellation);
        signedIn.Path.ShouldBe("/");
        return browser;
    }

    private async Task<Browser> SignInAsFriendAsync(ServerPermissions granted)
    {
        var temporary = await _panel.CreateFriendAsync("anna");
        var friend = await _panel.FindUserAsync("anna");
        await using (var scope = _panel.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(_owner, friend.UserId, _server.Id, granted, Cancellation)).Succeeded.ShouldBeTrue();
        }

        var browser = _panel.CreateBrowser();
        var signIn = await browser.OpenAsync("/account/sign-in", Cancellation);
        var password = await browser.SubmitAsync(signIn, "sign-in", new Dictionary<string, string>
        {
            ["Input.UserName"] = "anna",
            ["Input.Password"] = temporary,
        }, Cancellation);
        var home = await browser.SubmitAsync(password, "change-password", new Dictionary<string, string>
        {
            ["Input.CurrentPassword"] = temporary,
            ["Input.NewPassword"] = FriendPassword,
            ["Input.ConfirmPassword"] = FriendPassword,
        }, Cancellation);
        home.Path.ShouldBe("/");
        return browser;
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

    private static byte[] Zip(params (string Name, int Size)[] entries)
    {
        using var packed = new MemoryStream();
        using (var archive = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, size) in entries)
            {
                using var content = archive.CreateEntry(name).Open();
                content.Write(new byte[size]);
            }
        }

        return packed.ToArray();
    }

    private sealed record Refusal(string Message);
}

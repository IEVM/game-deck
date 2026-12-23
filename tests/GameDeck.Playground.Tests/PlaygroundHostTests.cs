using System.Net;
using GameDeck.Core;
using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Playground.Tests;

public sealed class PlaygroundHostTests : IAsyncLifetime
{
    private readonly WebApplicationFactory<Program> _playground = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _playground.DisposeAsync();

    [Fact]
    public async Task Visitors_are_signed_in_as_the_sample_owner_without_a_login()
    {
        var page = await CreateBrowser().OpenAsync("/users", Cancellation);

        page.Path.ShouldBe("/users");
        page.Text.ShouldContain("Signed in as owner");
        page.Document.QuerySelector(".environment-banner")!.TextContent.ShouldContain("Playground: every server here is simulated.");
    }

    [Fact]
    public async Task The_sample_owner_finds_a_newer_catalog_version_waiting()
    {
        var page = await CreateBrowser().OpenAsync("/catalog", Cancellation);

        page.Document.QuerySelector("[data-in-use] [data-version]")!.TextContent.ShouldStartWith("2026.12.19.1");
        page.Document.QuerySelector("[data-waiting] [data-version]")!.TextContent.ShouldStartWith("2026.12.20.1");
        page.Document.QuerySelector("[data-summary]")!.TextContent.ShouldBe("1 added, 1 removed, 1 changed");
        page.Document.QuerySelector("[data-change=enshrouded] [data-servers]")!.TextContent.ShouldBe("Run by Enshrouded.");
    }

    [Fact]
    public async Task The_sample_owner_updates_Minecraft_and_it_runs_again()
    {
        // The host and its sample servers start with the first request.
        await CreateBrowser().OpenAsync("/", Cancellation);
        await using var scope = _playground.Services.CreateAsyncScope();
        var owner = await scope.ServiceProvider.GetRequiredService<UserManager<User>>().FindByNameAsync("owner");
        var actor = Actor.ForUser(owner!.UserId);
        var minecraft = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().ListAsync(actor, Cancellation)).Value.Single(server => server.Name == "Minecraft");

        (await scope.ServiceProvider.GetRequiredService<GameUpdates>().UpdateAsync(actor, minecraft.Id, Cancellation)).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => _playground.Services.GetRequiredService<ServerOperations>().Find(minecraft.Id) is null);
        var logged = (await _playground.Services.GetRequiredService<IActivityLog>().ListRecentAsync(1, Cancellation)).Single();
        logged.Action.ShouldBe(ActivityAction.GameUpdated);
        logged.Details.ShouldStartWith("undo point minecraft/data/world.backup-");
    }

    [Fact]
    public async Task The_sample_owner_restores_Minecrafts_world_from_the_day_before()
    {
        await CreateBrowser().OpenAsync("/", Cancellation);
        await using var scope = _playground.Services.CreateAsyncScope();
        var owner = await scope.ServiceProvider.GetRequiredService<UserManager<User>>().FindByNameAsync("owner");
        var actor = Actor.ForUser(owner!.UserId);
        var minecraft = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().ListAsync(actor, Cancellation)).Value.Single(server => server.Name == "Minecraft");
        var restores = scope.ServiceProvider.GetRequiredService<WorldRestores>();
        var points = (await restores.ListAsync(actor, minecraft.Id, Cancellation)).Value.Points;
        points.Count.ShouldBe(2);

        (await restores.RestoreAsync(actor, minecraft.Id, points[0].Folder, Cancellation)).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => _playground.Services.GetRequiredService<ServerOperations>().Find(minecraft.Id) is null);
        var logged = (await _playground.Services.GetRequiredService<IActivityLog>().ListRecentAsync(1, Cancellation)).Single();
        logged.Action.ShouldBe(ActivityAction.WorldRestored);
        logged.Details.ShouldStartWith($"put back {points[0].Folder}; the world before is undo point minecraft/data/world.backup-");
    }

    [Fact]
    public async Task View_as_switches_to_the_sample_friend_who_cannot_manage_users()
    {
        var browser = CreateBrowser();
        var home = await browser.OpenAsync("/", Cancellation);

        var asFriend = await browser.SubmitAsync(home, ViewAsForm(home), new Dictionary<string, string> { ["account"] = "friend" }, Cancellation);

        asFriend.Path.ShouldBe("/");
        asFriend.Text.ShouldContain("Signed in as friend");
        (await browser.OpenAsync("/users", Cancellation)).Path.ShouldBe("/account/access-denied");
    }

    [Fact]
    public async Task Choosing_signed_out_shows_the_real_sign_in_page_and_stays_signed_out()
    {
        var browser = CreateBrowser();
        var home = await browser.OpenAsync("/", Cancellation);

        var signIn = await browser.SubmitAsync(home, ViewAsForm(home), new Dictionary<string, string> { ["account"] = "signed-out" }, Cancellation);

        signIn.Path.ShouldBe("/account/sign-in");
        signIn.Text.ShouldContain("friend / playground-friend");
        (await browser.OpenAsync("/", Cancellation)).Path.ShouldBe("/account/sign-in");
    }

    [Fact]
    public async Task View_as_refuses_a_post_without_the_form_token()
    {
        var browser = CreateBrowser();
        await browser.OpenAsync("/", Cancellation);

        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["account"] = "friend" });
        using var response = await browser.Client.PostAsync(new Uri("/playground/view-as", UriKind.Relative), content, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private Browser CreateBrowser()
    {
        var client = _playground.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        // The automatic sign-in only answers pages, as a browser asks for them.
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html");
        return new Browser(client);
    }

    private static AngleSharp.Dom.IElement ViewAsForm(Page page) =>
        page.Document.QuerySelector("form[action='/playground/view-as']")
        ?? throw new InvalidOperationException("The page has no view-as switch.");
}

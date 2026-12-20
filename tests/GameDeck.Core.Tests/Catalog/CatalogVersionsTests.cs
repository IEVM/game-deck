using GameDeck.Core.Activity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Updates;
using GameDeck.Simulation.Catalog;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Catalog;

/// <summary>With the catalog's releases in memory, and no version kept at the start.</summary>
public sealed class CatalogVersionsTests : IAsyncLifetime
{
    private static readonly CatalogFile _valheim = new("valheim.yaml", """
        schema: 1
        id: valheim
        name: Valheim
        world:
          folder: worlds_local
          marker: "*.db"
        """);

    private TestServices _services = null!;
    private Actor _owner = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedCatalogFeed Feed => _services.Provider.GetRequiredService<SimulatedCatalogFeed>();

    private CatalogDownloads Downloads => _services.Provider.GetRequiredService<CatalogDownloads>();

    private GameCatalog Catalog => _services.Provider.GetRequiredService<GameCatalog>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _owner = await _services.CreateOwnerAsync();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task A_new_version_waits_for_the_owner_who_puts_it_in_use_and_it_is_logged()
    {
        var first = Feed.Publish("2026.12.19.1", SampleCatalog.Manifests(), "Minecraft and Enshrouded.");

        (await WithAsync(versions => versions.CheckAsync(_owner, Cancellation))).Succeeded.ShouldBeTrue();

        var state = await StateAsync();
        state.InUse.ShouldBeNull();
        state.Waiting.ShouldNotBeNull().Release.ShouldBe(first);
        state.Waiting.Files.ShouldBe(SampleCatalog.Manifests());
        state.Waiting.DownloadedAt.ShouldBe(_services.Time.GetUtcNow());
        (await Catalog.ReadAsync(Cancellation)).Games.ShouldBeEmpty();

        (await WithAsync(versions => versions.UseAsync(_owner, first.Version, Cancellation))).Succeeded.ShouldBeTrue();

        state = await StateAsync();
        state.InUse.ShouldNotBeNull().Release.ShouldBe(first);
        state.Waiting.ShouldBeNull();
        (await Catalog.ReadAsync(Cancellation)).Games.Select(game => game.Id).ShouldBe(["enshrouded", "minecraft"]);

        var second = Feed.Publish("2026.12.20.1", [.. SampleCatalog.Manifests(), _valheim]);
        (await Downloads.RefreshAsync(Cancellation)).Succeeded.ShouldBeTrue();
        (await WithAsync(versions => versions.UseAsync(_owner, second.Version, Cancellation))).Succeeded.ShouldBeTrue();

        (await Catalog.ReadAsync(Cancellation)).Games.Select(game => game.Id).ShouldBe(["enshrouded", "minecraft", "valheim"]);
        state = await StateAsync();
        state.InUse.ShouldNotBeNull().Release.ShouldBe(second);
        state.Waiting.ShouldBeNull();
        var log = await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(10, Cancellation);
        log.Where(entry => entry.Action == ActivityAction.CatalogUsed).Select(entry => (entry.ActorName, entry.SubjectName, entry.Details)).ShouldBe(
        [
            (TestAccounts.OwnerName, "2026.12.20.1", "was 2026.12.19.1"),
            (TestAccounts.OwnerName, "2026.12.19.1", null),
        ]);
    }

    [Fact]
    public async Task Keeps_only_the_newest_version_waiting_and_none_it_has_already()
    {
        Feed.Publish("2026.12.19.1", SampleCatalog.Manifests());
        await Downloads.RefreshAsync(Cancellation);
        await WithAsync(versions => versions.UseAsync(_owner, Version("2026.12.19.1"), Cancellation));

        // The one in use, and one older than it, are not kept again.
        (await Downloads.RefreshAsync(Cancellation)).Succeeded.ShouldBeTrue();
        Feed.Publish("2026.12.18.1", SampleCatalog.Manifests());
        (await Downloads.RefreshAsync(Cancellation)).Succeeded.ShouldBeTrue();
        (await StateAsync()).Waiting.ShouldBeNull();

        Feed.Publish("2026.12.20.1", SampleCatalog.Manifests());
        await Downloads.RefreshAsync(Cancellation);
        var newest = Feed.Publish("2026.12.20.2", [.. SampleCatalog.Manifests(), _valheim]);
        await Downloads.RefreshAsync(Cancellation);

        var state = await StateAsync();
        state.InUse.ShouldNotBeNull().Release.Version.ShouldBe(Version("2026.12.19.1"));
        state.Waiting.ShouldNotBeNull().Release.ShouldBe(newest);

        // The one that waited before can no longer be put in use.
        (await WithAsync(versions => versions.UseAsync(_owner, Version("2026.12.20.1"), Cancellation))).Error
            .ShouldBe(CatalogErrors.NotWaiting("2026.12.20.1"));
        (await StateAsync()).InUse!.Release.Version.ShouldBe(Version("2026.12.19.1"));
    }

    [Fact]
    public async Task Refuses_a_whole_version_with_a_manifest_it_cannot_read_and_keeps_what_it_had()
    {
        await _services.UseSampleCatalogAsync();
        var future = new CatalogFile("valheim.yaml", "schema: 2\nid: valheim\n");
        Feed.Publish("2026.12.20.1", [.. SampleCatalog.Manifests(), future]);

        var refused = await WithAsync(versions => versions.CheckAsync(_owner, Cancellation));

        refused.Error.ShouldNotBeNull().Code.ShouldBe("catalog.newer-schema");
        refused.Error.Message.ShouldStartWith("valheim.yaml: It is written for version 2 of the manifest schema");
        var state = await StateAsync();
        state.Waiting.ShouldBeNull();
        state.Refused.ShouldBe(new CatalogRefusal(Version("2026.12.20.1"), refused.Error));
        (await Catalog.ReadAsync(Cancellation)).Games.Count.ShouldBe(2);

        // Once a version can be used, it is no longer refused.
        Feed.Publish("2026.12.20.2", SampleCatalog.Manifests());
        (await Downloads.RefreshAsync(Cancellation)).Succeeded.ShouldBeTrue();
        (await StateAsync()).Refused.ShouldBeNull();
    }

    [Fact]
    public async Task Refuses_a_manifest_named_for_another_game()
    {
        Feed.Publish("2026.12.20.1", [_valheim with { Name = "viking.yaml" }]);

        (await Downloads.RefreshAsync(Cancellation)).Error.ShouldBe(CatalogErrors.Misnamed("viking.yaml", "valheim"));
        (await StateAsync()).Waiting.ShouldBeNull();
    }

    [Fact]
    public async Task Refuses_an_archive_that_is_not_the_one_published()
    {
        var download = SampleCatalog.Pack(SampleCatalog.Manifests());
        Feed.Publish("2026.12.20.1", download with { Archive = SampleCatalog.Pack([_valheim]).Archive });

        (await Downloads.RefreshAsync(Cancellation)).Error.ShouldBe(CatalogErrors.ChecksumDiffers);
        (await StateAsync()).Waiting.ShouldBeNull();
    }

    [Fact]
    public async Task Says_when_GitHub_cannot_be_asked_and_keeps_what_it_had()
    {
        await _services.UseSampleCatalogAsync();

        (await Downloads.RefreshAsync(Cancellation)).Error.ShouldBe(CatalogErrors.FeedUnreachable);
        (await Catalog.ReadAsync(Cancellation)).Games.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Only_the_owner_sees_checks_and_chooses_the_catalog()
    {
        var version = Feed.Publish("2026.12.19.1", SampleCatalog.Manifests()).Version;
        await Downloads.RefreshAsync(Cancellation);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        foreach (var actor in new[] { friend, Actor.Anonymous })
        {
            (await WithAsync(versions => versions.GetAsync(actor, Cancellation))).Error.ShouldBe(CatalogErrors.OwnerOnly);
            (await WithAsync(versions => versions.CheckAsync(actor, Cancellation))).Error.ShouldBe(CatalogErrors.OwnerOnly);
            (await WithAsync(versions => versions.UseAsync(actor, version, Cancellation))).Error.ShouldBe(CatalogErrors.OwnerOnly);
        }

        (await StateAsync()).InUse.ShouldBeNull();
    }

    private async Task<CatalogVersionsState> StateAsync() =>
        (await WithAsync(versions => versions.GetAsync(_owner, Cancellation))).Value;

    private async Task<T> WithAsync<T>(Func<CatalogVersions, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<CatalogVersions>());
    }

    private static ReleaseVersion Version(string text) =>
        ReleaseVersion.TryParse(text, out var version) ? version : throw new ArgumentException(text, nameof(text));
}

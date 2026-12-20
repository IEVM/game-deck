using GameDeck.Core.Catalog;
using GameDeck.Simulation.Catalog;
using GameDeck.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

public sealed class CatalogStorageTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Keeps_one_version_waiting_and_one_in_use_and_the_manifests_of_no_other()
    {
        await using var services = await TestServices.StartAsync();
        var store = services.Provider.GetRequiredService<ICatalogStore>();
        var source = services.Provider.GetRequiredService<ICatalogSource>();

        await store.KeepWaitingAsync(Version(1, SampleCatalog.Manifests()), Cancellation);
        await store.KeepWaitingAsync(Version(2, SampleCatalog.Manifests().Take(1)), Cancellation);
        (await store.UseWaitingAsync(TestCatalog.Version(1), Cancellation)).ShouldBeFalse();
        (await source.ListAsync(Cancellation)).ShouldBeEmpty();

        (await store.UseWaitingAsync(TestCatalog.Version(2), Cancellation)).ShouldBeTrue();
        await store.KeepWaitingAsync(Version(3, SampleCatalog.Manifests()), Cancellation);
        (await store.UseWaitingAsync(TestCatalog.Version(3), Cancellation)).ShouldBeTrue();

        var inUse = (await store.FindAsync(CatalogVersionState.InUse, Cancellation)).ShouldNotBeNull();
        var expected = Version(3, SampleCatalog.Manifests());
        inUse.Release.ShouldBe(expected.Release);
        inUse.DownloadedAt.ShouldBe(expected.DownloadedAt);
        inUse.Files.ShouldBe(expected.Files);
        (await store.FindAsync(CatalogVersionState.Waiting, Cancellation)).ShouldBeNull();
        (await source.ListAsync(Cancellation)).ShouldBe(SampleCatalog.Manifests(), ignoreOrder: true);

        await using var context = services.CreateDbContext();
        (await context.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM CatalogManifests").SingleAsync(Cancellation))
            .ShouldBe(SampleCatalog.Manifests().Count);
    }

    [Fact]
    public async Task Database_refuses_a_second_version_in_the_same_state()
    {
        await using var services = await TestServices.StartAsync();
        await services.UseSampleCatalogAsync();
        await using var context = services.CreateDbContext();

        await Should.ThrowAsync<SqliteException>(() => context.Database.ExecuteSqlAsync(
            $"INSERT INTO CatalogVersions (Version, State, Page, PublishedAt, Notes, DownloadedAt) VALUES ('2026.12.02.1', 'InUse', 'https://github.com/', 0, '', 0)",
            Cancellation));
    }

    private static CatalogVersion Version(int number, IEnumerable<CatalogFile> files)
    {
        var version = TestCatalog.Version(number);
        return new CatalogVersion(
            new CatalogRelease(version, new Uri($"https://github.com/IEVM/game-deck-catalog/releases/tag/{version}"), new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), $"Version {number}."),
            new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            [.. files.OrderBy(file => file.Name, StringComparer.Ordinal)]);
    }
}

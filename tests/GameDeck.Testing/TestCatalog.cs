using GameDeck.Core.Catalog;
using GameDeck.Core.Updates;
using GameDeck.Simulation.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Testing;

/// <summary>Puts manifests in use as the panel's catalog directly, without the checks a downloaded version goes through.</summary>
public static class TestCatalog
{
    /// <summary>Puts the sample catalog, Minecraft and Enshrouded, in use.</summary>
    public static Task UseSampleCatalogAsync(this TestServices services) =>
        services.UseCatalogAsync(SampleCatalog.Manifests());

    /// <summary>Puts those manifests in use, as a version numbered after the one in use before, which goes.</summary>
    public static Task<ReleaseVersion> UseCatalogAsync(this TestServices services, IEnumerable<CatalogFile> files)
    {
        ArgumentNullException.ThrowIfNull(services);

        return UseCatalogAsync(services.Provider, files);
    }

    /// <summary>
    /// Puts those manifests in use in the panel with these services, as a version numbered
    /// after the one in use before, which goes.
    /// </summary>
    public static async Task<ReleaseVersion> UseCatalogAsync(IServiceProvider services, IEnumerable<CatalogFile> files)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(files);

        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var store = services.GetRequiredService<ICatalogStore>();
        var before = await store.FindAsync(CatalogVersionState.InUse);
        var version = Version(before is null ? 1 : before.Release.Version.Number + 1);
        var release = new CatalogRelease(version, new Uri($"https://github.com/IEVM/game-deck-catalog/releases/tag/{version}"), now, "");
        await store.KeepWaitingAsync(new CatalogVersion(release, now, [.. files]));
        await store.UseWaitingAsync(version);
        return version;
    }

    /// <summary>The test catalog's versions: of 1 December 2026, numbered from 1.</summary>
    public static ReleaseVersion Version(int number) =>
        ReleaseVersion.TryParse($"2026.12.01.{number}", out var version) ? version : throw new ArgumentOutOfRangeException(nameof(number));
}

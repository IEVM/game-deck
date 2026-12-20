using GameDeck.Core.Servers;

namespace GameDeck.Core.Catalog;

/// <summary>What a catalog version changes against the one in use, game by game.</summary>
public static class CatalogChanges
{
    private const string Extension = ".yaml";

    /// <summary>
    /// The games one version adds, removes or changes against the other, by name, each with
    /// the servers that run it. A game is its manifest, named for its id; a game whose
    /// manifest is the same in both is not listed.
    /// </summary>
    public static IReadOnlyList<GameChange> Between(
        IReadOnlyList<CatalogFile> inUse,
        IReadOnlyList<CatalogFile> waiting,
        IReadOnlyList<ServerSummary> servers)
    {
        ArgumentNullException.ThrowIfNull(inUse);
        ArgumentNullException.ThrowIfNull(waiting);
        ArgumentNullException.ThrowIfNull(servers);

        var before = inUse.ToDictionary(file => file.Name, StringComparer.Ordinal);
        var after = waiting.ToDictionary(file => file.Name, StringComparer.Ordinal);
        var changes = new List<GameChange>();
        foreach (var name in before.Keys.Union(after.Keys, StringComparer.Ordinal))
        {
            var old = before.GetValueOrDefault(name);
            var @new = after.GetValueOrDefault(name);
            if (old?.Text == @new?.Text)
            {
                continue;
            }

            var id = name.EndsWith(Extension, StringComparison.Ordinal) ? name[..^Extension.Length] : name;
            var kind = (old, @new) switch
            {
                (null, _) => GameChangeKind.Added,
                (_, null) => GameChangeKind.Removed,
                _ => GameChangeKind.Changed,
            };
            changes.Add(new GameChange(
                id,
                NameOf((@new ?? old)!, id),
                kind,
                LineDiff.Compare(old?.Text ?? "", @new?.Text ?? ""),
                [.. servers.Where(server => server.Game == id).Select(server => server.Name).Order(StringComparer.CurrentCultureIgnoreCase)]));
        }

        return [.. changes.OrderBy(change => change.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(change => change.Id, StringComparer.Ordinal)];
    }

    // The game's name, as its manifest gives it; its id if the panel cannot read it any more.
    private static string NameOf(CatalogFile file, string id) =>
        GameManifestReader.Read(file.Text) is { Succeeded: true } manifest ? manifest.Value.Name : id;
}

/// <summary>Whether a version adds a game, removes it or changes its manifest.</summary>
public enum GameChangeKind
{
    Added,
    Removed,
    Changed,
}

/// <summary>A game a catalog version adds, removes or changes, its manifest's lines before and after, and the servers, by name, that run it.</summary>
public sealed record GameChange(string Id, string Name, GameChangeKind Kind, IReadOnlyList<DiffLine> Diff, IReadOnlyList<string> Servers);

using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Catalog;

/// <summary>
/// The games the panel knows, read from the catalog's manifests each time it is asked, so
/// a changed catalog counts at once. A manifest that cannot be read, or that names a game
/// another one already does, is left out, and the catalog says why. The log says it once.
/// </summary>
public sealed partial class GameCatalog(ICatalogSource source, ILogger<GameCatalog> logger)
{
    private readonly ConcurrentDictionary<CatalogProblem, bool> _logged = new();

    public async Task<CatalogContents> ReadAsync(CancellationToken cancellationToken = default)
    {
        var games = new List<GameManifest>();
        var problems = new List<CatalogProblem>();

        // In the order of their file names, so the same one wins each time.
        foreach (var file in (await source.ListAsync(cancellationToken)).OrderBy(file => file.Name, StringComparer.Ordinal))
        {
            var read = GameManifestReader.Read(file.Text);
            if (!read.Succeeded)
            {
                problems.Add(new CatalogProblem(file.Name, read.Error));
            }
            else if (games.Find(game => game.Id == read.Value.Id) is { } first)
            {
                problems.Add(new CatalogProblem(file.Name, CatalogErrors.Twice(read.Value.Id, first.Name)));
            }
            else
            {
                games.Add(read.Value);
            }
        }

        foreach (var problem in problems.Where(problem => _logged.TryAdd(problem, true)))
        {
            LogLeftOut(logger, problem.File, problem.Error.Message);
        }

        return new CatalogContents([.. games.OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase)], problems);
    }

    /// <summary>The game the catalog knows by that id; null if it does not.</summary>
    public async Task<GameManifest?> FindAsync(string id, CancellationToken cancellationToken = default) =>
        (await ReadAsync(cancellationToken)).Games.FirstOrDefault(game => game.Id == id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The catalog leaves out {File}: {Reason}")]
    private static partial void LogLeftOut(ILogger logger, string file, string reason);
}

/// <summary>The games, by name, and the manifests left out.</summary>
public sealed record CatalogContents(IReadOnlyList<GameManifest> Games, IReadOnlyList<CatalogProblem> Problems);

/// <summary>A manifest left out of the catalog, and why.</summary>
public sealed record CatalogProblem(string File, Error Error);

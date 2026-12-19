using GameDeck.Core.Catalog;
using GameDeck.Infrastructure.Catalog;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GameDeck.Web.Catalog;

/// <summary>
/// <c>dotnet GameDeck.Web.dll --check-catalog &lt;folder&gt;</c>: reads a folder of manifests
/// as the panel reads its catalog, and says which games it knows and which manifests it
/// would leave out, and why. The catalog's own checks run it in the newest image, so the
/// catalog never publishes a manifest that GameDeck cannot read.
/// </summary>
public static class CatalogCheck
{
    public const string Argument = "--check-catalog";

    /// <returns>The exit code: 0 if every manifest can be read, 1 if one cannot or there are none, 2 for wrong arguments.</returns>
    public static async Task<int> RunAsync(IReadOnlyList<string> arguments, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (arguments is not [Argument, var folder])
        {
            await error.WriteLineAsync($"usage: dotnet GameDeck.Web.dll {Argument} <folder>");
            return 2;
        }

        var directory = Path.GetFullPath(folder);
        if (!Directory.Exists(directory))
        {
            await error.WriteLineAsync($"There is no folder {directory}.");
            return 1;
        }

        var source = new FolderCatalogSource(Options.Create(new CatalogOptions { Directory = directory }));
        var contents = await new GameCatalog(source, NullLogger<GameCatalog>.Instance).ReadAsync();
        foreach (var problem in contents.Problems)
        {
            await error.WriteLineAsync($"{problem.File}: {problem.Error.Message}");
        }

        if (contents.Problems.Count > 0)
        {
            await error.WriteLineAsync($"GameDeck leaves out {Count(contents.Problems.Count)} of {Count(contents.Problems.Count + contents.Games.Count)}.");
            return 1;
        }

        if (contents.Games.Count == 0)
        {
            await error.WriteLineAsync($"There are no manifests, .yaml or .yml files, in {directory}.");
            return 1;
        }

        await output.WriteLineAsync($"GameDeck reads all {Count(contents.Games.Count)}:");
        foreach (var game in contents.Games)
        {
            await output.WriteLineAsync($"  {game.Name} ({game.Id})");
        }

        return 0;
    }

    private static string Count(int manifests) => manifests == 1 ? "1 manifest" : $"{manifests} manifests";
}

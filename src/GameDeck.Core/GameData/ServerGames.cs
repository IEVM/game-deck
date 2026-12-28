using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.GameData;

/// <summary>
/// Which game each server runs, and where in the game data folder its data is. The owner
/// sets both; everyone signed in sees whether each server's world is where its game keeps
/// it, which shows a wrong folder before anything relies on it.
/// </summary>
public sealed class ServerGames(
    UserManager<User> users,
    IServerStore servers,
    GameCatalog catalog,
    IGameFiles files,
    IActivityLog activity,
    TimeProvider time)
{
    /// <summary>How deep the folders go that the owner is offered as data folders.</summary>
    public const int SuggestedDepth = 2;

    /// <summary>What the owner may choose from: the catalog's games, and the folders in the game data folder.</summary>
    public async Task<Result<GameChoices>> ListChoicesAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true })
        {
            return ServerErrors.OwnerOnly;
        }

        var games = (await catalog.ReadAsync(cancellationToken)).Games;
        var folders = files.IsAvailable ? await files.ListFoldersAsync(SuggestedDepth, cancellationToken) : [];
        return new GameChoices(games, folders, files.IsAvailable);
    }

    /// <summary>
    /// Sets the server's game, by its id in the catalog, and its data folder; null or blank
    /// for none. The game has to be in the catalog and the folder in the game data folder.
    /// For the owner only.
    /// </summary>
    public async Task<Result> SetAsync(
        Actor actor,
        ServerId id,
        string? game,
        string? dataFolder,
        CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        var gameId = string.IsNullOrWhiteSpace(game) ? null : game.Trim();
        var folder = string.IsNullOrWhiteSpace(dataFolder) ? null : dataFolder.Trim().TrimEnd('/');
        if (folder is not null && (folder.Length > Server.MaxDataFolderLength || !GameFolder.IsInside(folder)))
        {
            return GameDataErrors.InvalidFolder;
        }

        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        if (server.Game == gameId && server.DataFolder == folder)
        {
            return Result.Success();
        }

        // A game the catalog has dropped may stay as it is.
        var manifest = gameId is null ? null : await catalog.FindAsync(gameId, cancellationToken);
        if (gameId is not null && manifest is null && gameId != server.Game)
        {
            return GameDataErrors.UnknownGame(gameId);
        }

        if (folder is not null && folder != server.DataFolder)
        {
            if (!files.IsAvailable)
            {
                return GameDataErrors.NoGameData;
            }

            if (!await files.FolderExistsAsync(folder, cancellationToken))
            {
                return GameDataErrors.FolderMissing(folder);
            }
        }

        server.Runs(gameId, folder);
        await servers.UpdateAsync(server, cancellationToken);

        var details = $"{manifest?.Name ?? gameId ?? "no game"}, {(folder is null ? "no data folder" : $"data in {folder}")}";
        await activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), ActivityAction.ServerGameChanged, owner.UserId, owner.UserName, server.Name, details),
            cancellationToken);
        return Result.Success();
    }

    /// <summary>What the panel finds of the world of each server with a game or a data folder.</summary>
    public async Task<Result<IReadOnlyDictionary<ServerId, WorldCheck>>> CheckAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is null)
        {
            return ServerErrors.NotSignedIn;
        }

        var games = (await catalog.ReadAsync(cancellationToken)).Games.ToDictionary(game => game.Id, StringComparer.Ordinal);
        var checks = new Dictionary<ServerId, WorldCheck>();
        foreach (var server in await servers.ListAsync(cancellationToken))
        {
            if (server.Game is not null || server.DataFolder is not null)
            {
                var game = server.Game is { } id ? games.GetValueOrDefault(id) : null;
                checks[server.Id] = new WorldCheck(server.Game, game, server.DataFolder, await StateAsync(server, game, cancellationToken));
            }
        }

        return checks;
    }

    private async Task<WorldState> StateAsync(ServerSummary server, GameManifest? game, CancellationToken cancellationToken)
    {
        if (server.Game is not null && game is null)
        {
            return WorldState.UnknownGame;
        }

        if (server.DataFolder is not { } folder)
        {
            return WorldState.NoDataFolder;
        }

        if (!files.IsAvailable)
        {
            return WorldState.NoGameData;
        }

        if (!await files.FolderExistsAsync(folder, cancellationToken))
        {
            return WorldState.DataFolderMissing;
        }

        if (game is null)
        {
            return WorldState.NoGame;
        }

        return await files.HasFileAsync(GameFolder.World(folder, game.World), game.World.Marker, cancellationToken)
            ? WorldState.Found
            : WorldState.Missing;
    }
}

/// <summary>The games in the catalog, and the folders a server's data may be in.</summary>
/// <param name="Games">The catalog's games, by name.</param>
/// <param name="Folders">The folders in the game data folder, <see cref="ServerGames.SuggestedDepth"/> deep.</param>
/// <param name="HasGameData">Whether the panel has a game data folder at all.</param>
public sealed record GameChoices(IReadOnlyList<GameManifest> Games, IReadOnlyList<string> Folders, bool HasGameData);

using GameDeck.Core.Catalog;

namespace GameDeck.Core.GameData;

/// <summary>
/// Has a running game hold its world's files still, so the panel can back them up without
/// stopping it, as its manifest's <see cref="BackupManifest"/> says: for minecraft, it sends
/// save-off and save-all flush over RCON, and save-on once the backup is made, as
/// <see cref="GameRcon"/> reaches it.
/// </summary>
public sealed class WorldSaves(GameRcon rcon, TimeProvider time)
{
    /// <summary>How long it waits before it asks a second time to save again.</summary>
    public static TimeSpan RetryDelay { get; } = TimeSpan.FromSeconds(5);

    private static readonly string[] _hold = ["save-off", "save-all flush"];
    private static readonly string[] _release = ["save-on"];

    /// <summary>Has the game stop saving and save all it has; where to ask it to save again after, or why it could not.</summary>
    internal async Task<Result<RconAddress>> HoldAsync(string container, WorldSave save, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(save);

        var address = await rcon.AddressAsync(container, save.Settings, save.Rcon, cancellationToken);
        if (!address.Succeeded)
        {
            return address.Error;
        }

        var sent = await rcon.SendAsync(address.Value, _hold, cancellationToken);
        return sent.Succeeded ? address.Value : sent.Error;
    }

    /// <summary>Has the game save again, asking a second time if the first fails.</summary>
    internal async Task<Result> ReleaseAsync(RconAddress address, CancellationToken cancellationToken)
    {
        var sent = await rcon.SendAsync(address, _release, cancellationToken);
        if (sent.Succeeded)
        {
            return Result.Success();
        }

        await Task.Delay(RetryDelay, time, cancellationToken);
        sent = await rcon.SendAsync(address, _release, cancellationToken);
        return sent.Succeeded ? Result.Success() : sent.Error;
    }
}

/// <summary>How to have a game hold its world still while it runs, for one server.</summary>
/// <param name="Settings">The file with RCON's settings, in the game data folder.</param>
/// <param name="Rcon">The keys in it, as the manifest names them.</param>
public sealed record WorldSave(string Settings, RconManifest Rcon);

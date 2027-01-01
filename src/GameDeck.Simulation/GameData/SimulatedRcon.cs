using GameDeck.Core;
using GameDeck.Core.GameData;

namespace GameDeck.Simulation.GameData;

/// <summary>
/// Stands in for the game servers' RCON: each listens where <see cref="Listen"/> says, with
/// its password, answers each command as Minecraft would, and keeps whether the game saves.
/// A server nothing listens for cannot be reached, as when it is not on the panel's network.
/// </summary>
public sealed class SimulatedRcon : IRconClient
{
    private readonly Lock _lock = new();
    private readonly Dictionary<(string Host, int Port), Listener> _listeners = [];

    /// <summary>Has a server listen at the host and port, with the password; it saves at first.</summary>
    public void Listen(string host, int port, string password)
    {
        lock (_lock)
        {
            _listeners[(host, port)] = new Listener(password);
        }
    }

    /// <summary>Has the server stop listening, so it cannot be reached.</summary>
    public void Close(string host, int port)
    {
        lock (_lock)
        {
            _listeners.Remove((host, port));
        }
    }

    /// <summary>Has the server answer save-on as if it broke, the next <paramref name="times"/> times.</summary>
    public void FailSaveOn(string host, int port, int times)
    {
        lock (_lock)
        {
            _listeners[(host, port)].SaveOnFailures = times;
        }
    }

    /// <summary>The commands the server was sent, in order.</summary>
    public IReadOnlyList<string> SentTo(string host, int port)
    {
        lock (_lock)
        {
            return _listeners.TryGetValue((host, port), out var listener) ? [.. listener.Sent] : [];
        }
    }

    /// <summary>Whether the game saves on its own, as it does until save-off and again after save-on.</summary>
    public bool Saves(string host, int port)
    {
        lock (_lock)
        {
            return _listeners[(host, port)].Saves;
        }
    }

    public Task<Result<IReadOnlyList<string>>> SendAsync(RconAddress address, IReadOnlyList<string> commands, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(commands);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_lock)
        {
            if (!_listeners.TryGetValue((address.Host, address.Port), out var listener))
            {
                return Task.FromResult<Result<IReadOnlyList<string>>>(
                    RconErrors.Unreachable(address, "there is no container of that name on the networks the panel is on."));
            }

            if (listener.Password != address.Password)
            {
                return Task.FromResult<Result<IReadOnlyList<string>>>(RconErrors.WrongPassword(address));
            }

            List<string> replies = [];
            foreach (var command in commands)
            {
                if (command == "save-on" && listener.SaveOnFailures > 0)
                {
                    listener.SaveOnFailures--;
                    return Task.FromResult<Result<IReadOnlyList<string>>>(RconErrors.Broke(address, "the connection was reset."));
                }

                listener.Sent.Add(command);
                replies.Add(Answer(listener, command));
            }

            return Task.FromResult<Result<IReadOnlyList<string>>>(replies);
        }
    }

    // As Minecraft answers them.
    private static string Answer(Listener listener, string command)
    {
        switch (command)
        {
            case "save-off":
                listener.Saves = false;
                return "Automatic saving is now disabled";
            case "save-on":
                listener.Saves = true;
                return "Automatic saving is now enabled";
            case "save-all flush":
                return "Saving the game (this may take a moment!)Saved the game";
            default:
                return $"Unknown or incomplete command, see below for error{command}<--[HERE]";
        }
    }

    private sealed class Listener(string password)
    {
        public string Password { get; } = password;

        public List<string> Sent { get; } = [];

        public bool Saves { get; set; } = true;

        public int SaveOnFailures { get; set; }
    }
}

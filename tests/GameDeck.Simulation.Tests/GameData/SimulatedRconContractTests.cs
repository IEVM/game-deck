using GameDeck.Core.GameData;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;

namespace GameDeck.Simulation.Tests.GameData;

public sealed class SimulatedRconContractTests : RconClientContract
{
    private readonly SimulatedRcon _rcon = new(new SimulatedGameFiles());

    protected override IRconClient Client => _rcon;

    protected override RconAddress Nowhere { get; } = new("valheim", 25575, Password);

    protected override Task<RconAddress> ListenAsync(string password)
    {
        _rcon.Listen("minecraft", 25575, password);
        return Task.FromResult(new RconAddress("minecraft", 25575, password));
    }

    protected override IReadOnlyList<string> SentTo(RconAddress address) => _rcon.SentTo(address.Host, address.Port);
}

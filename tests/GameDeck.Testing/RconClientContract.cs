using GameDeck.Core.GameData;
using Shouldly;
using Xunit;

namespace GameDeck.Testing;

/// <summary>
/// What every <see cref="IRconClient"/> must do, run against a server speaking the protocol
/// over TCP and against the simulated RCON. A test class inherits this and says how to have
/// a server listen, which answers as Minecraft does.
/// </summary>
public abstract class RconClientContract
{
    protected const string Password = "a password the game made";

    protected static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    protected abstract IRconClient Client { get; }

    /// <summary>Has a server listen with the password; where it listens.</summary>
    protected abstract Task<RconAddress> ListenAsync(string password);

    /// <summary>Where nothing listens.</summary>
    protected abstract RconAddress Nowhere { get; }

    /// <summary>The commands the server at the address was sent, in order.</summary>
    protected abstract IReadOnlyList<string> SentTo(RconAddress address);

    [Fact]
    public async Task Sends_each_command_after_logging_in_and_returns_each_reply()
    {
        var address = await ListenAsync(Password);

        var replies = await Client.SendAsync(address, ["save-off", "save-all flush"], Cancellation);

        replies.Value.Count.ShouldBe(2);
        replies.Value[0].ShouldBe("Automatic saving is now disabled");
        replies.Value[1].ShouldEndWith("Saved the game");
        SentTo(address).ShouldBe(["save-off", "save-all flush"]);
    }

    [Fact]
    public async Task Sends_nothing_with_a_wrong_password()
    {
        var address = await ListenAsync(Password);

        var refused = await Client.SendAsync(address with { Password = "a guess" }, ["save-off"], Cancellation);

        refused.Error.ShouldBe(RconErrors.WrongPassword(address));
        SentTo(address).ShouldBeEmpty();
    }

    [Fact]
    public async Task Says_when_nothing_listens()
    {
        var refused = await Client.SendAsync(Nowhere, ["save-off"], Cancellation);

        refused.Error!.Code.ShouldBe("rcon.unreachable");
        refused.Error.Message.ShouldStartWith($"RCON at {Nowhere} could not be reached: ");
        refused.Error.Message.ShouldNotContain(Nowhere.Password);
    }
}

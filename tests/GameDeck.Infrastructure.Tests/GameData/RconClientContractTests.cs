using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using GameDeck.Core.GameData;
using GameDeck.Infrastructure.GameData;
using GameDeck.Testing;

namespace GameDeck.Infrastructure.Tests.GameData;

/// <summary>The client against a server on this machine that speaks RCON as Minecraft does.</summary>
public sealed class RconClientContractTests : RconClientContract, IAsyncDisposable
{
    private readonly RconClient _client = new(TimeProvider.System);
    private readonly List<TestRconServer> _servers = [];

    protected override IRconClient Client => _client;

    protected override RconAddress Nowhere { get; } = new("127.0.0.1", UnusedPort(), Password);

    public async ValueTask DisposeAsync()
    {
        foreach (var server in _servers)
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Skips_the_empty_reply_a_Source_server_sends_before_it_logs_in()
    {
        var address = await ListenAsync(Password, emptyReplyFirst: true);

        (await Client.SendAsync(address, ["save-on"], Cancellation)).Value.ShouldBe(["Automatic saving is now enabled"]);
    }

    [Fact]
    public async Task Says_when_the_server_answers_what_is_no_packet()
    {
        var address = await ListenAsync(Password, emptyReplyFirst: false, lengthOfReplies: RconClient.MaxPacketLength + 1);

        var broke = await Client.SendAsync(address, ["save-off"], Cancellation);

        broke.Error!.Code.ShouldBe("rcon.broke");
        broke.Error.Message.ShouldBe($"RCON at {address} did not answer as it should: A packet said it was {RconClient.MaxPacketLength + 1} bytes long.");
    }

    protected override Task<RconAddress> ListenAsync(string password) => ListenAsync(password, emptyReplyFirst: false);

    protected override IReadOnlyList<string> SentTo(RconAddress address) =>
        _servers.Single(server => server.Port == address.Port).Sent;

    private Task<RconAddress> ListenAsync(string password, bool emptyReplyFirst, int? lengthOfReplies = null)
    {
        var server = new TestRconServer(password, emptyReplyFirst, lengthOfReplies);
        _servers.Add(server);
        return Task.FromResult(new RconAddress("127.0.0.1", server.Port, password));
    }

    private static int UnusedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Answers one connection at a time, as Minecraft does: the login, then each command.</summary>
    private sealed class TestRconServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stopping = new();
        private readonly Task _serving;
        private readonly string _password;
        private readonly bool _emptyReplyFirst;
        private readonly int? _lengthOfReplies;
        private readonly List<string> _sent = [];

        public TestRconServer(string password, bool emptyReplyFirst, int? lengthOfReplies)
        {
            _password = password;
            _emptyReplyFirst = emptyReplyFirst;
            _lengthOfReplies = lengthOfReplies;
            _listener.Start();
            _serving = ServeAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public IReadOnlyList<string> Sent
        {
            get
            {
                lock (_sent)
                {
                    return [.. _sent];
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stopping.CancelAsync();
            _listener.Stop();
            try
            {
                await _serving;
            }
            catch (OperationCanceledException)
            {
            }

            _stopping.Dispose();
        }

        private async Task ServeAsync()
        {
            while (!_stopping.IsCancellationRequested)
            {
                using var client = await _listener.AcceptTcpClientAsync(_stopping.Token);
                try
                {
                    await AnswerAsync(client.GetStream(), _stopping.Token);
                }
                catch (IOException)
                {
                    // The client went away.
                }
            }
        }

        private async Task AnswerAsync(NetworkStream stream, CancellationToken cancellationToken)
        {
            var (loginId, _, password) = await ReadAsync(stream, cancellationToken);
            if (_emptyReplyFirst)
            {
                await WriteAsync(stream, loginId, 0, "", cancellationToken);
            }

            if (password != _password)
            {
                await WriteAsync(stream, -1, 2, "", cancellationToken);
                return;
            }

            await WriteAsync(stream, loginId, 2, "", cancellationToken);
            while (true)
            {
                var (id, _, command) = await ReadAsync(stream, cancellationToken);
                lock (_sent)
                {
                    _sent.Add(command);
                }

                if (_lengthOfReplies is { } length)
                {
                    var header = new byte[4];
                    BinaryPrimitives.WriteInt32LittleEndian(header, length);
                    await stream.WriteAsync(header, cancellationToken);
                    return;
                }

                await WriteAsync(stream, id, 0, command switch
                {
                    "save-off" => "Automatic saving is now disabled",
                    "save-on" => "Automatic saving is now enabled",
                    "save-all flush" => "Saving the game (this may take a moment!)Saved the game",
                    _ => "Unknown or incomplete command",
                }, cancellationToken);
            }
        }

        private static async Task<(int Id, int Type, string Text)> ReadAsync(NetworkStream stream, CancellationToken cancellationToken)
        {
            var header = new byte[4];
            await stream.ReadExactlyAsync(header, cancellationToken);
            var packet = new byte[BinaryPrimitives.ReadInt32LittleEndian(header)];
            await stream.ReadExactlyAsync(packet, cancellationToken);
            return (
                BinaryPrimitives.ReadInt32LittleEndian(packet),
                BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(4)),
                Encoding.UTF8.GetString(packet, 8, packet.Length - 10));
        }

        private static async Task WriteAsync(NetworkStream stream, int id, int type, string text, CancellationToken cancellationToken)
        {
            var body = Encoding.UTF8.GetBytes(text);
            var packet = new byte[14 + body.Length];
            BinaryPrimitives.WriteInt32LittleEndian(packet, packet.Length - 4);
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), id);
            BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8), type);
            body.CopyTo(packet, 12);
            await stream.WriteAsync(packet, cancellationToken);
        }
    }
}

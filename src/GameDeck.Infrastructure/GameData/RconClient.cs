using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using GameDeck.Core;
using GameDeck.Core.GameData;

namespace GameDeck.Infrastructure.GameData;

/// <summary>
/// Speaks the Source RCON protocol over TCP, as Minecraft does: each packet is its length,
/// an ID, a type and a text, all little-endian, with two zero bytes at the end. It logs in
/// with the password, then sends each command and reads the reply with its ID. Each
/// connection may take <see cref="Timeout"/> in all.
/// </summary>
public sealed class RconClient(TimeProvider time) : IRconClient
{
    /// <summary>How long one connection, from connecting to the last reply, may take.</summary>
    public static TimeSpan Timeout { get; } = TimeSpan.FromSeconds(30);

    /// <summary>The longest packet it reads: Minecraft's replies are at most 4 KiB of text.</summary>
    public const int MaxPacketLength = 64 * 1024;

    private const int Response = 0;
    private const int Command = 2;
    private const int AuthResponse = 2;
    private const int Auth = 3;

    public async Task<Result<IReadOnlyList<string>>> SendAsync(RconAddress address, IReadOnlyList<string> commands, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(commands);

        using var timeout = new CancellationTokenSource(Timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(address.Host, address.Port, linked.Token);
        }
        catch (SocketException exception)
        {
            return RconErrors.Unreachable(address, exception.SocketErrorCode switch
            {
                SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain =>
                    "there is no container of that name on the networks the panel is on.",
                SocketError.ConnectionRefused => "nothing listens on that port.",
                _ => $"{exception.Message.TrimEnd('.')}.",
            });
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return RconErrors.Unreachable(address, $"it did not answer within {Timeout.TotalSeconds:0} seconds.");
        }

        try
        {
            var stream = client.GetStream();
            await WriteAsync(stream, 1, Auth, address.Password, linked.Token);

            // A Source server may send an empty response first; Minecraft does not.
            Packet reply;
            do
            {
                reply = await ReadAsync(stream, linked.Token);
            }
            while (reply.Type != AuthResponse);

            if (reply.Id == -1)
            {
                return RconErrors.WrongPassword(address);
            }

            List<string> replies = [];
            for (var index = 0; index < commands.Count; index++)
            {
                var id = index + 2;
                await WriteAsync(stream, id, Command, commands[index], linked.Token);
                do
                {
                    reply = await ReadAsync(stream, linked.Token);
                }
                while (reply.Id != id || reply.Type != Response);

                replies.Add(reply.Text);
            }

            return replies;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return RconErrors.Broke(address, $"it did not answer within {Timeout.TotalSeconds:0} seconds.");
        }
        catch (Exception exception) when (exception is IOException or SocketException or InvalidDataException)
        {
            return RconErrors.Broke(address, $"{exception.Message.TrimEnd('.')}.");
        }
    }

    private static async Task WriteAsync(NetworkStream stream, int id, int type, string text, CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetBytes(text);
        var packet = new byte[4 + 4 + 4 + body.Length + 2];
        BinaryPrimitives.WriteInt32LittleEndian(packet, packet.Length - 4);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), id);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8), type);
        body.CopyTo(packet, 12);
        await stream.WriteAsync(packet, cancellationToken);
    }

    private static async Task<Packet> ReadAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, cancellationToken);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 10 or > MaxPacketLength)
        {
            throw new InvalidDataException($"A packet said it was {length} bytes long");
        }

        var packet = new byte[length];
        await stream.ReadExactlyAsync(packet, cancellationToken);
        var id = BinaryPrimitives.ReadInt32LittleEndian(packet);
        var type = BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(4));
        var text = Encoding.UTF8.GetString(packet, 8, length - 10);
        return new Packet(id, type, text);
    }

    private readonly record struct Packet(int Id, int Type, string Text);
}

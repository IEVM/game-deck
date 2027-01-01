using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Docker.DotNet;

namespace GameDeck.Infrastructure.Containers;

/// <summary>
/// Reads a container's log with a request of its own. Docker.DotNet first inspects the
/// container, to learn whether it writes to a terminal, and inspecting shows the container's
/// environment variables, which the socket proxy keeps from the panel. Docker tells the same
/// in the type of the log's response.
/// </summary>
internal sealed class DockerLogs(HttpClient http)
{
    // A container with a terminal writes one stream as it is; Docker frames stdout and
    // stderr of the others. Docker 23 and later say which; older ones frame both alike.
    private const string Raw = "application/vnd.docker.raw-stream";

    /// <summary>
    /// The container's lines from where <paramref name="from"/> says, then each new one,
    /// until it stops; or null if there is no container with this ID.
    /// </summary>
    public Task<MultiplexedStream?> FollowAsync(string id, From from, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(from);
        return OpenAsync(id, $"follow=1&{from.Query}", cancellationToken);
    }

    /// <summary>
    /// The container's last lines, as many as given, each after the time Docker wrote it
    /// down and a space, without waiting for more; or null if there is no container with
    /// this ID.
    /// </summary>
    public Task<MultiplexedStream?> ReadAsync(string id, int tail, CancellationToken cancellationToken) =>
        OpenAsync(id, $"timestamps=1&{From.Tail(tail).Query}", cancellationToken);

    private async Task<MultiplexedStream?> OpenAsync(string id, string query, CancellationToken cancellationToken)
    {
        var path = $"containers/{Uri.EscapeDataString(id)}/logs?stdout=1&stderr=1&{query}";
        var response = await http.GetAsync(new Uri(path, UriKind.Relative), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            response.Dispose();
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            var status = response.StatusCode;
            var message = await response.Content.ReadAsStringAsync(cancellationToken);
            response.Dispose();
            throw new HttpRequestException($"Docker answered {(int)status} to reading a container's log: {message.Trim()}", null, status);
        }

        // Closing the stream closes the response.
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return new MultiplexedStream(stream, multiplexed: response.Content.Headers.ContentType?.MediaType != Raw);
    }

    /// <summary>Which of the lines a container wrote before come first.</summary>
    public sealed record From(string Query)
    {
        /// <summary>The last lines, as many as given.</summary>
        public static From Tail(int lines) => new(string.Create(CultureInfo.InvariantCulture, $"tail={lines}"));

        /// <summary>
        /// Every line written at or after the time, which Docker takes in seconds since 1970,
        /// to the nanosecond.
        /// </summary>
        public static From Since(DateTimeOffset time)
        {
            var ticks = (time - DateTimeOffset.UnixEpoch).Ticks;
            var seconds = Math.DivRem(ticks, TimeSpan.TicksPerSecond, out var rest);
            return new(string.Create(CultureInfo.InvariantCulture, $"tail=all&since={seconds}.{rest * TimeSpan.NanosecondsPerTick:D9}"));
        }
    }

    /// <summary>A client for Docker's API at <c>unix://</c> or <c>tcp://</c>, which waits as long as a log goes on.</summary>
    public static HttpClient CreateClient(Uri endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

#pragma warning disable CA2000 // The client owns its handler.
        return endpoint.Scheme switch
        {
            "unix" => new HttpClient(new SocketsHttpHandler { ConnectCallback = (_, cancellationToken) => ConnectAsync(endpoint.AbsolutePath, cancellationToken) })
            {
                // Any host will do: the socket is the address.
                BaseAddress = new Uri("http://docker/"),
                Timeout = Timeout.InfiniteTimeSpan,
            },
            "tcp" => new HttpClient
            {
                BaseAddress = new UriBuilder(Uri.UriSchemeHttp, endpoint.Host, endpoint.Port).Uri,
                Timeout = Timeout.InfiniteTimeSpan,
            },
            _ => throw new NotSupportedException($"The panel reaches Docker at unix:// or tcp:// only, not at {endpoint}."),
        };
#pragma warning restore CA2000
    }

    private static async ValueTask<Stream> ConnectAsync(string path, CancellationToken cancellationToken)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

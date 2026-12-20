using System.Net.Http.Headers;
using GameDeck.Core;

namespace GameDeck.Infrastructure.GitHub;

/// <summary>Requests to GitHub as GameDeck makes them: public, without a token, saying who asks.</summary>
internal static class GitHubRequests
{
    /// <summary>A request to GitHub's REST API.</summary>
    public static HttpRequestMessage Api(Uri address)
    {
        var request = Download(address);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        return request;
    }

    /// <summary>A request for a file, such as a release's asset.</summary>
    public static HttpRequestMessage Download(Uri address)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("GameDeck", PanelVersion.Current));
        return request;
    }

    /// <summary>The file's bytes, but no more than that many: a larger one is cut short there.</summary>
    public static async Task<byte[]> ReadAtMostAsync(HttpClient client, Uri address, int length, CancellationToken cancellationToken)
    {
        using var request = Download(address);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[length];
        var read = 0;
        while (read < length && await stream.ReadAsync(buffer.AsMemory(read), cancellationToken) is var count and > 0)
        {
            read += count;
        }

        return buffer[..read];
    }
}

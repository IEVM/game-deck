using System.Net;

namespace GameDeck.Infrastructure.Tests.Containers;

/// <summary>The socket proxy refuses what the panel never asks of Docker.</summary>
public sealed class SocketProxyTests(SocketProxy proxy) : IClassFixture<SocketProxy>
{
    [Theory]
    [InlineData("POST", "/containers/create")]
    [InlineData("POST", "/v1.47/containers/create")]
    [InlineData("DELETE", "/containers/some-server")]
    [InlineData("POST", "/containers/some-server/exec")]
    [InlineData("POST", "/containers/some-server/kill")]
    [InlineData("POST", "/containers/some-server/update")]
    [InlineData("POST", "/containers/some-server/start/extra")]
    [InlineData("GET", "/containers/some-server/archive")]
    [InlineData("PUT", "/containers/some-server/archive")]
    [InlineData("GET", "/containers/some-server/json")]
    [InlineData("GET", "/v1.47/containers/some-server/json")]
    [InlineData("GET", "/containers/some-server/json/extra")]
    [InlineData("GET", "/containers/some-server/top")]
    [InlineData("GET", "/containers/some-server/stats/extra")]
    [InlineData("GET", "/images/json")]
    [InlineData("POST", "/images/create")]
    [InlineData("GET", "/volumes")]
    [InlineData("POST", "/build")]
    public async Task Refuses_what_the_panel_never_asks(string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));

        using var response = await proxy.Http.SendAsync(request, TestContext.Current.CancellationToken);

        // 403 for a path not allowed, 405 for a method with nothing allowed. Docker would
        // answer 404 for a container that does not exist, so neither reached it.
        response.StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.MethodNotAllowed);
    }
}

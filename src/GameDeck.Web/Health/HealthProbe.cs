namespace GameDeck.Web.Health;

/// <summary>
/// Asks the running panel whether it is healthy, for Docker's health check. The image has
/// no shell and no curl, so the check runs the panel itself with <see cref="Argument"/>.
/// </summary>
public static class HealthProbe
{
    public const string Argument = "--health";

    public static readonly Uri Path = new("health", UriKind.Relative);

    /// <summary>Asks the panel on this machine; returns the exit code Docker expects: 0 if healthy, 1 if not.</summary>
    public static async Task<int> RunAsync()
    {
        using var client = CreateClient(TimeSpan.FromSeconds(5));
        return await IsHealthyAsync(client) ? 0 : 1;
    }

    /// <summary>A client for the panel on this machine.</summary>
    internal static HttpClient CreateClient(TimeSpan timeout)
    {
        // The first port the panel listens on, as ASP.NET Core reads the same variable.
        var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';')[0] ?? "8080";
        return new HttpClient
        {
            BaseAddress = new Uri($"http://localhost:{port}/"),
            Timeout = timeout,
        };
    }

    /// <summary>Whether the panel the client talks to answers that it is healthy.</summary>
    public static async Task<bool> IsHealthyAsync(HttpClient client, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);

        try
        {
            using var response = await client.GetAsync(Path, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Timed out: a panel that does not answer is not healthy.
            return false;
        }
    }
}

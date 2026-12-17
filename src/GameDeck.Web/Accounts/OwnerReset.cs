using GameDeck.Core.Accounts;

namespace GameDeck.Web.Accounts;

/// <summary>
/// <c>dotnet GameDeck.Web.dll --reset-owner</c>, run in the panel's container on the host, as
/// the deployment guide says: lets an owner back in who has lost both their password and
/// their recovery codes. Having the host is what allows it; the pages never can.
/// </summary>
public static class OwnerReset
{
    public const string Argument = "--reset-owner";

    /// <returns>The exit code: 0 once the owner is reset, 1 when there is no owner.</returns>
    public static async Task<int> RunAsync(IServiceProvider services, TextWriter output, TextWriter error)
    {
        await using var scope = services.CreateAsyncScope();
        var reset = await scope.ServiceProvider.GetRequiredService<OwnerRecovery>().ResetAsync();
        if (reset.Error is { } refused)
        {
            await error.WriteLineAsync(refused.Message);
            return 1;
        }

        var password = reset.Value;
        await output.WriteLineAsync($"""
            The owner's password and two-factor authentication are reset, and the owner is signed out everywhere.
            Sign in as {password.UserName} with this password. The panel then asks you to choose your own and to add an authenticator app again.

                {password.Password}
            """);
        return 0;
    }
}

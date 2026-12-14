using GameDeck.Core.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GameDeck.Ui.Accounts;

/// <summary>Writes the setup code to the log when the panel starts without an owner.</summary>
internal sealed partial class SetupCodeAnnouncer(
    IServiceScopeFactory scopeFactory,
    SetupCode setupCode,
    ILogger<SetupCodeAnnouncer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        if (await scope.ServiceProvider.GetRequiredService<OwnerSetup>().IsPendingAsync(cancellationToken))
        {
            LogSetupCode(logger, setupCode.Value, AccountPaths.Setup);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Warning, Message = "GameDeck has no owner yet. Open {SetupPath} and enter this setup code: {SetupCode}")]
    private static partial void LogSetupCode(ILogger logger, string setupCode, string setupPath);
}

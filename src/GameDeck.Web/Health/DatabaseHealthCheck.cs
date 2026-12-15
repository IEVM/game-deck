using GameDeck.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GameDeck.Web.Health;

/// <summary>
/// The panel is healthy when its database answers. A self-update rolls back when the new
/// version is not. Docker being unreachable does not count: the panel then says so itself.
/// </summary>
public sealed class DatabaseHealthCheck(IDbContextFactory<GameDeckDbContext> contexts) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using var database = await contexts.CreateDbContextAsync(cancellationToken);
        return await database.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The database does not answer.");
    }
}

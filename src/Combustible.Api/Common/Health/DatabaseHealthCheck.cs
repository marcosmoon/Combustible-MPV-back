using Combustible.Api.Data;

using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Combustible.Api.Common.Health;

/// <summary>The API is useless without its database, so <c>/health</c> answers 503 when it cannot be reached.</summary>
public class DatabaseHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("No se puede conectar a la base de datos.");
}
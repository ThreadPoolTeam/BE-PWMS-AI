using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Pwms.Persistence;

/// <summary>Ready means PostgreSQL accepts a connection and answers a query.</summary>
internal sealed class DatabaseReadyCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("SELECT 1");
        await command.ExecuteScalarAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}

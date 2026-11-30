using AeroZone.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AeroZone.Web.Operations;

internal sealed class SqlReadinessCheck(IDbContextFactory<AppDbContext> contexts) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
    {
        try
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            var configured = db.Database.GetConnectionString();
            if (string.IsNullOrWhiteSpace(configured))
                return HealthCheckResult.Unhealthy();

            var target = new SqlConnectionStringBuilder(configured)
            {
                ConnectTimeout = 3,
                ConnectRetryCount = 0
            };
            await using var connection = new SqlConnection(target.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1;";
            command.CommandTimeout = 2;
            return await command.ExecuteScalarAsync(cancellationToken) is 1
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy();
        }
        catch (Exception error) when (error is SqlException or ArgumentException or InvalidOperationException or OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy();
        }
    }
}

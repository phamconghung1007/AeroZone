using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AEROZONE_SQL_TEST_CONNECTION")))
            Skip = "Run scripts/db-verify.ps1 -Action SqlTests with the isolated AeroZone SQL Server container.";
    }
}

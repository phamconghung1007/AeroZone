using System.Data;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AeroZone.Infrastructure.Persistence.Seeding;

public static partial class DevelopmentDatabase
{
    public static void RequireDemoSeed(bool development, bool enabled)
    {
        if (!development || !enabled)
            throw new InvalidOperationException("Demo seeding requires Development and explicit AllowDemoSeed configuration.");
    }

    public static SqlConnectionStringBuilder RequireLocalTarget(string? connectionString, bool testDatabase = false)
    {
        var target = new SqlConnectionStringBuilder(connectionString ?? string.Empty);
        var nameAllowed = testDatabase
            ? TestDatabaseName().IsMatch(target.InitialCatalog)
            : target.InitialCatalog == "AeroZoneDb";
        if (target.DataSource != "127.0.0.1,14330" || !nameAllowed || target.IntegratedSecurity ||
            target.UserID.Length == 0 || target.Password.Length == 0 || target.AttachDBFilename.Length != 0 ||
            target.FailoverPartner.Length != 0 || target.UserInstance || target.Encrypt == SqlConnectionEncryptOption.Optional)
        {
            throw new InvalidOperationException("Use the encrypted, isolated AeroZone Docker database at 127.0.0.1,14330.");
        }
        return target;
    }

    public static async Task CheckEngineAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await CheckEngineAsync((SqlConnection)db.Database.GetDbConnection(), cancellationToken);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    public static async Task CheckEngineAsync(SqlConnection connection, CancellationToken cancellationToken = default)
    {
        if (connection.State != ConnectionState.Open)
            throw new InvalidOperationException("Engine verification requires an open SQL connection.");
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT CAST(SERVERPROPERTY('MachineName') AS nvarchar(128)),
                CAST(SERVERPROPERTY('ProductMajorVersion') AS int),
                CAST(SERVERPROPERTY('Edition') AS nvarchar(128)), @@VERSION;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) ||
            !string.Equals(reader.GetString(0), "aerozone-sql", StringComparison.OrdinalIgnoreCase) ||
            reader.GetInt32(1) != 16 || !reader.GetString(2).Contains("Developer", StringComparison.OrdinalIgnoreCase) ||
            !reader.GetString(3).Contains("Linux", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The SQL engine is not the AeroZone SQL Server 2022 Developer Linux container.");
        }
    }

    [GeneratedRegex("^AeroZoneDb_Test_[a-f0-9]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex TestDatabaseName();
}

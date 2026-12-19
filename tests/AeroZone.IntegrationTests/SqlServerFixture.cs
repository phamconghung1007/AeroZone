using System.Security.Cryptography;
using AeroZone.Infrastructure.Persistence;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Networks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;
using Xunit;

namespace AeroZone.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "Isolated SQL Server";
}

public sealed class SqlServerFixture : IAsyncLifetime
{
    private const string Image = "mcr.microsoft.com/mssql/server@sha256:11927f5edc5122658e90b3a80ee36e8aef779310bf771415c1d89271859c73fd";
    private readonly string hostname = $"azt-{Guid.NewGuid():N}"[..15];
    private readonly string runtimePassword = NewPassword();
    private readonly string maintenancePassword = NewPassword();
    private MsSqlContainer? container;
    private INetwork? vietQrNetwork;

    public string EngineEvidence { get; private set; } = string.Empty;
    internal const string VietQrImageVariable = "AEROZONE_VIETQR_LINUX_IMAGE";
    internal const string VietQrSqlAlias = "fixture-sql";
    internal string VietQrNetworkName => vietQrNetwork?.Name ?? throw new InvalidOperationException("VietQR fixture network has not started.");

    public async Task InitializeAsync()
    {
        var builder = new MsSqlBuilder(Image)
            .WithDockerEndpoint(OperatingSystem.IsWindows()
                ? "npipe://./pipe/docker_engine"
                : "unix:///var/run/docker.sock")
            .WithHostname(hostname)
            .WithEnvironment("MSSQL_PID", "Developer")
            .WithPassword(NewPassword())
            .WithCreateParameterModifier(parameters => parameters.HostConfig!.PortBindings["1433/tcp"][0].HostIP = "127.0.0.1");

        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            if (Environment.GetEnvironmentVariable(VietQrImageVariable) is { Length: > 0 })
            {
                // Attach at creation so Docker publishes the host SQL port on this bridge.
                vietQrNetwork = new NetworkBuilder().WithName($"aerozone-az023-qr-{Guid.NewGuid():N}").Build();
                await vietQrNetwork.CreateAsync(deadline.Token);
                builder = builder.WithNetwork(vietQrNetwork).WithNetworkAliases(VietQrSqlAlias);
            }
            container = builder.Build();
            await container.StartAsync(deadline.Token);
            Assert.NotEqual(14330, container.GetMappedPublicPort(1433));

            await using var sql = new SqlConnection(Target("master").ConnectionString);
            await sql.OpenAsync(deadline.Token);
            await using var command = sql.CreateCommand();
            command.CommandText = """
                SELECT CONVERT(nvarchar(128), SERVERPROPERTY('MachineName')),
                       CONVERT(int, SERVERPROPERTY('ProductMajorVersion')),
                       CONVERT(nvarchar(128), SERVERPROPERTY('ProductVersion')),
                       CONVERT(nvarchar(128), SERVERPROPERTY('Edition')), @@VERSION, DB_ID(N'AeroZoneDb');
                """;
            await using (var reader = await command.ExecuteReaderAsync(deadline.Token))
            {
                Assert.True(await reader.ReadAsync(deadline.Token));
                Assert.Equal(hostname, reader.GetString(0), ignoreCase: true);
                Assert.Equal(16, reader.GetInt32(1));
                var version = reader.GetString(2);
                var edition = reader.GetString(3);
                var platform = reader.GetString(4);
                Assert.Equal("16.0.4315.2", version);
                Assert.Contains("Developer", edition);
                Assert.Contains("Linux", platform);
                Assert.Contains("Ubuntu 22.04", platform);
                Assert.Contains("X64", platform, StringComparison.OrdinalIgnoreCase);
                Assert.True(reader.IsDBNull(5));
                EngineEvidence = $"SQL fixture image: {Image}; ProductVersion={version}; Edition={edition}; @@VERSION={platform}";
            }

            // The password contains only a fixed prefix and random hexadecimal characters.
            command.CommandText = $"CREATE LOGIN [aerozone_app] WITH PASSWORD = N'{runtimePassword}', CHECK_POLICY = ON;";
            await command.ExecuteNonQueryAsync(deadline.Token);
            command.CommandText = $"CREATE LOGIN [aerozone_otp_maintenance] WITH PASSWORD = N'{maintenancePassword}', CHECK_POLICY = ON;";
            await command.ExecuteNonQueryAsync(deadline.Token);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async Task WithDatabaseAsync(Func<AppDbContext, DbContextOptions<AppDbContext>, Task> test)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(Target($"AeroZoneDb_Test_{Guid.NewGuid():N}").ConnectionString).Options;
        await using var db = new AppDbContext(options);
        // The local Docker SQL engine can take longer than 30 seconds to provision a fresh database.
        // Keep the longer timeout confined to fixture DDL so the test itself uses its usual limits.
        var commandTimeout = db.Database.GetCommandTimeout();
        try
        {
            db.Database.SetCommandTimeout(TimeSpan.FromSeconds(90));
            await db.Database.MigrateAsync();
        }
        finally
        {
            db.Database.SetCommandTimeout(commandTimeout);
        }
        await test(db, options);
    }

    public async Task<string> CreateRuntimeConnectionAsync(AppDbContext database, bool authenticationWrites = false)
    {
        await database.Database.ExecuteSqlRawAsync("""
            CREATE USER [aerozone_app] FOR LOGIN [aerozone_app];
            ALTER ROLE [db_datareader] ADD MEMBER [aerozone_app];
            """);
        if (authenticationWrites)
        {
            var grants = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "auth-permissions.sql"));
            await database.Database.ExecuteSqlRawAsync(grants);
        }
        var target = Target(database.Database.GetDbConnection().Database);
        target.UserID = "aerozone_app";
        target.Password = runtimePassword;
        return target.ConnectionString;
    }

    internal async Task<string> CreateOtpMaintenanceConnectionAsync(AppDbContext database)
    {
        var grants = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "otp-maintenance-permissions.sql"));
        await database.Database.ExecuteSqlRawAsync(grants);
        var target = Target(database.Database.GetDbConnection().Database);
        target.UserID = "aerozone_otp_maintenance";
        target.Password = maintenancePassword;
        return target.ConnectionString;
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (container is not null)
            {
                await container.DisposeAsync();
                container = null;
            }
        }
        finally
        {
            if (vietQrNetwork is not null)
            {
                await vietQrNetwork.DisposeAsync();
                vietQrNetwork = null;
            }
        }
    }

    private SqlConnectionStringBuilder Target(string database) => new(container!.GetConnectionString())
    {
        DataSource = $"127.0.0.1,{container.GetMappedPublicPort(1433)}",
        InitialCatalog = database,
        Pooling = false,
        ConnectTimeout = 5,
        ConnectRetryCount = 0
    };

    private static string NewPassword() => "Az9_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
}

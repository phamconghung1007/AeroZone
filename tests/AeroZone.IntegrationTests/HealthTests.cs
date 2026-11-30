using System.Net;
using AeroZone.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class HealthTests
{
    [Fact]
    public async Task MissingRuntimeConfigurationDoesNotAffectLiveness()
    {
        using var factory = new AeroZoneWebApplicationFactory();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = "" })));
        using var client = host.CreateClient();
        await AssertHealthAsync(client, "/health/live", HttpStatusCode.OK, "Healthy");
        await AssertHealthAsync(client, "/health/ready", HttpStatusCode.ServiceUnavailable, "Unhealthy");
    }

    internal static async Task AssertHealthAsync(HttpClient client, string path, HttpStatusCode expected, string body)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(body, await response.Content.ReadAsStringAsync());
    }
}

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed class SqlHealthTests(SqlServerFixture fixture)
{
    [Fact]
    public Task ReadinessUsesRuntimeLoginAndHidesDetailsWhenDatabaseIsUnavailable() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            var connection = await fixture.CreateRuntimeConnectionAsync(db);
            await using (var probe = new SqlConnection(connection))
            {
                await probe.OpenAsync();
                await using var command = probe.CreateCommand();
                command.CommandText = "SELECT ORIGINAL_LOGIN();";
                Assert.Equal("aerozone_app", await command.ExecuteScalarAsync());
            }
            using var factory = new AeroZoneWebApplicationFactory();
            using var readyHost = WithConnection(factory, connection);
            using var readyClient = readyHost.CreateClient();
            await using var context = await readyHost.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
            Assert.True(context.Database.GetConnectionString() == connection, "Web must use the fixture's runtime target.");
            await HealthTests.AssertHealthAsync(readyClient, "/health/ready", HttpStatusCode.OK, "Healthy");

            var unreachable = new SqlConnectionStringBuilder(connection)
            {
                InitialCatalog = $"Missing_{Guid.NewGuid():N}"
            };
            using var unavailableHost = WithConnection(factory, unreachable.ConnectionString);
            using var unavailableClient = unavailableHost.CreateClient();
            await HealthTests.AssertHealthAsync(unavailableClient, "/health/ready", HttpStatusCode.ServiceUnavailable, "Unhealthy");
            await HealthTests.AssertHealthAsync(unavailableClient, "/health/live", HttpStatusCode.OK, "Healthy");
        });

    private static Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> WithConnection(
        AeroZoneWebApplicationFactory factory, string connection) => factory.WithWebHostBuilder(builder =>
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["ConnectionStrings:Default"] = connection })));
}

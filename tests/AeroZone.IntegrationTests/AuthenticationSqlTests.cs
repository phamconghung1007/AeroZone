using System.Net;
using System.Text.RegularExpressions;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Persistence.Seeding;
using AeroZone.Infrastructure.Security;
using AeroZone.Infrastructure.Time;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AeroZone.IntegrationTests;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed class AuthenticationSqlTests(SqlServerFixture fixture)
{
    internal const string FixturePassword = "123456";
    internal static readonly Uri Origin = new("https://localhost:18443");

    [Fact]
    public Task ResolvesOnlyEligibleUniqueIdentifiersAndPersistsAudit() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var user = await db.Users.SingleAsync(x => x.Username == "customer1");
            var customer = await db.Customers.SingleAsync(x => x.UserId == user.Id);
            customer.Email = "person.name+tag@xn--bcher-kva.de";
            var staff = await db.Users.SingleAsync(x => x.Username == "staff1_1");
            var tier = customer.MembershipTierId;
            db.Customers.Add(new Customer
            {
                UserId = staff.Id, FullName = "Fixture staff contact", MembershipTierId = tier,
                Email = "staff@example.invalid", EmailVerifiedAt = customer.CreatedAt, CreatedAt = customer.CreatedAt, IsActive = true
            });
            db.Customers.Add(new Customer
            {
                FullName = "Fixture guest", MembershipTierId = tier, PhoneNumber = "0900000029",
                CreatedAt = customer.CreatedAt, IsActive = true
            });
            var unverifiedUser = await db.Users.SingleAsync(x => x.Username == "customer2");
            var unverified = await db.Customers.SingleAsync(x => x.UserId == unverifiedUser.Id);
            unverified.EmailVerifiedAt = null;
            await db.SaveChangesAsync();
            var connection = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            using var root = new AeroZoneWebApplicationFactory();
            using var host = Configure(root, connection);
            using var scope = host.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAccountAuthentication>();
            foreach (var (identifier, owner) in new[]
            {
                (" ADMIN ", "admin"), ("manager1", "manager1"), ("staff1_1", "staff1_1"),
                ("customer1", "customer1"), (" PERSON.NAME+TAG@BÜCHER.DE ", "customer1"),
                ("0900000001", "customer1"), ("+84900000001", "customer1"), ("84900000001", "customer1")
            })
            {
                var result = await auth.LoginAsync(identifier, FixturePassword, Guid.NewGuid(), default);
                Assert.True(result.IsSuccess, result.Error?.Code);
                Assert.Equal(owner, result.Data!.Identity.Username);
                Assert.Equal("AccountSession", result.Data.ToString());
            }

            Assert.All(await Task.WhenAll(new[] { "staff@example.invalid", "customer2@example.invalid", "0900000029", "unknown" }
                .Select(id => auth.LoginAsync(id, FixturePassword, Guid.NewGuid(), default))),
                result => Assert.Equal("AUTH_INVALID", result.Error?.Code));
            db.ChangeTracker.Clear();
            var collision = await db.Users.SingleAsync(x => x.Username == "staff1_1");
            collision.Username = "0900000001";
            await db.SaveChangesAsync();
            var correlation = Guid.NewGuid();
            Assert.Equal("AUTH_INVALID", (await auth.LoginAsync("0900000001", FixturePassword, correlation, default)).Error?.Code);
            var audit = await db.AuditLogs.SingleAsync(x => x.CorrelationId == correlation.ToString("N"));
            Assert.Equal("Authentication.Ambiguous", audit.Action);
            Assert.Null(audit.UserId);
            Assert.Null(audit.NewValues);
            Assert.Null(audit.IpAddress);
            Assert.Equal("Guest", audit.Username);
            Assert.StartsWith("$2a$12$", (await db.Users.AsNoTracking().SingleAsync(x => x.Id == user.Id)).PasswordHash);
        });

    [Fact]
    public Task ConcurrentFailuresLockAccountAndExpiryAllowsSuccessfulReset() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var clock = new MutableTimeProvider();
            var setting = await db.SystemSettings.SingleAsync(x => x.Key == "LoginLockoutMinutes");
            setting.Value = "2";
            await db.SaveChangesAsync();
            var connection = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            using var root = new AeroZoneWebApplicationFactory();
            using var host = Configure(root, connection, clock);
            using var scope = host.Services.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<IAccountAuthentication>();
            var before = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "admin");
            var failures = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
                auth.LoginAsync("admin", "wrong-fixture-password", Guid.NewGuid(), default)));
            Assert.Equal(4, failures.Count(x => x.Error?.Code == "AUTH_INVALID"));
            Assert.Single(failures, x => x.Error?.Code == "AUTH_LOCKED");
            var locked = await db.Users.AsNoTracking().SingleAsync(x => x.Id == before.Id);
            Assert.Equal(5, locked.FailedLoginCount);
            Assert.NotEqual(before.SecurityStamp, locked.SecurityStamp);
            Assert.Equal("AUTH_LOCKED", (await auth.LoginAsync("admin", FixturePassword, Guid.NewGuid(), default)).Error?.Code);
            Assert.Null(await auth.FindSessionAsync(before.Id, default));
            Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Action == "Authentication.Lockout"));
            clock.Advance(TimeSpan.FromMinutes(3));
            Assert.True((await auth.LoginAsync("admin", FixturePassword, Guid.NewGuid(), default)).IsSuccess);
            var updated = await db.Users.AsNoTracking().SingleAsync(x => x.Id == before.Id);
            Assert.Equal(0, updated.FailedLoginCount);
            Assert.Null(updated.LockoutEnd);
            Assert.NotNull(updated.LastLoginAt);
            Assert.Equal(6, await db.AuditLogs.CountAsync(x => x.Action == "Authentication.LoginFailed"));
        });

    [Fact]
    public Task CookiePolicyLogoutAndSessionInvalidationWorkOverHttps() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var clock = new MutableTimeProvider();
            var connection = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            using var root = new AeroZoneWebApplicationFactory();
            using var host = Configure(root, connection, clock);
            using var admin = NewClient(host);
            using var customer = NewClient(host);
            using var response = await LoginAsync(admin, "admin", remember: true, returnUrl: "/%252foutside.invalid");
            Assert.Equal("/ops/schedule", RedirectPath(response));
            var operationalCookie = Cookie(response);
            Assert.Contains("secure", operationalCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", operationalCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=lax", operationalCookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("path=/", operationalCookie, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("expires=", operationalCookie, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("domain=", operationalCookie, StringComparison.OrdinalIgnoreCase);
            using var remembered = await LoginAsync(customer, "customer1", remember: true, returnUrl: "https://outside.invalid/");
            Assert.Equal("/portal/search", RedirectPath(remembered));
            Assert.Contains("expires=", Cookie(remembered), StringComparison.OrdinalIgnoreCase);
            using var landing = await admin.GetAsync("/ops/schedule");
            Assert.Equal(HttpStatusCode.OK, landing.StatusCode);
            Assert.True(landing.Headers.CacheControl?.NoStore);
            using var forbidden = await customer.GetAsync("/ops/schedule");
            Assert.Equal("/error/403", RedirectPath(forbidden));
            using var csrfRejected = await admin.PostAsync("/account/logout", new FormUrlEncodedContent([]));
            Assert.Equal(HttpStatusCode.BadRequest, csrfRejected.StatusCode);
            using var getLogout = await admin.GetAsync("/account/logout");
            Assert.Equal(HttpStatusCode.MethodNotAllowed, getLogout.StatusCode);
            using var logout = await PostAsync(admin, "/account/logout", await TokenAsync(admin, "/ops/schedule"), []);
            Assert.Equal("/", RedirectPath(logout));
            using var afterLogout = await admin.GetAsync("/ops/schedule");
            Assert.StartsWith("/account/login", RedirectPath(afterLogout));
            Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Action == "Authentication.Logout"));

            db.ChangeTracker.Clear();
            var account = await db.Users.SingleAsync(x => x.Username == "customer1");
            account.SecurityStamp = new string('A', 64);
            await db.SaveChangesAsync();
            using var afterStamp = await customer.GetAsync("/portal/search");
            Assert.StartsWith("/account/login", RedirectPath(afterStamp));
            using var inactive = await LoginAsync(customer, "customer1");
            Assert.Equal("/portal/search", RedirectPath(inactive));
            await db.Entry(account).ReloadAsync();
            account.IsActive = false;
            await db.SaveChangesAsync();
            using var afterInactive = await customer.GetAsync("/portal/search");
            Assert.StartsWith("/account/login", RedirectPath(afterInactive));
            using var inactiveLogin = await LoginAsync(customer, "customer1");
            Assert.Equal(HttpStatusCode.OK, inactiveLogin.StatusCode);
            Assert.Contains("không chính xác", WebUtility.HtmlDecode(await inactiveLogin.Content.ReadAsStringAsync()));

            var manager = await db.Users.SingleAsync(x => x.Username == "manager1");
            manager.MustChangePassword = true;
            await db.SaveChangesAsync();
            using var restricted = NewClient(host);
            using var login = await LoginAsync(restricted, "manager1");
            Assert.Equal("/account/password-required", RedirectPath(login));
            using var restrictedLanding = await restricted.GetAsync("/ops/schedule");
            Assert.Equal("/account/password-required", RedirectPath(restrictedLanding));
            clock.Advance(TimeSpan.FromHours(3));
            using var expired = await restricted.GetAsync("/account/password-required");
            Assert.StartsWith("/account/login", RedirectPath(expired));
            using var persisted = NewClient(host);
            using var persistentLogin = await LoginAsync(persisted, "customer2", remember: true);
            Assert.Contains("expires=", Cookie(persistentLogin), StringComparison.OrdinalIgnoreCase);
            clock.Advance(TimeSpan.FromDays(13));
            using var day13 = await persisted.GetAsync("/portal/search");
            Assert.Equal(HttpStatusCode.OK, day13.StatusCode);
            Assert.False(day13.Headers.Contains("Set-Cookie"));
            clock.Advance(TimeSpan.FromDays(2));
            using var day15 = await persisted.GetAsync("/portal/search");
            Assert.StartsWith("/account/login", RedirectPath(day15));
        });

    [Fact]
    public Task RuntimePermissionsRejectUnrelatedWritesAndDdl() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            var target = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            await using var sql = new SqlConnection(target);
            await sql.OpenAsync();
            await using var command = sql.CreateCommand();
            command.CommandText = """
                UPDATE dbo.Users SET FailedLoginCount=0, MustChangePassword=0 WHERE 1=0;
                UPDATE dbo.ExternalLogins SET LastLoginAt=NULL WHERE 1=0;
                UPDATE dbo.VerificationChallenges SET FailedAttempts=0 WHERE 1=0;
                UPDATE dbo.Customers SET EmailVerifiedAt=NULL WHERE 1=0;
                DELETE FROM dbo.ExternalLogins WHERE 1=0;
                """;
            await command.ExecuteNonQueryAsync();
            foreach (var denied in new[]
            {
                "UPDATE dbo.Users SET CreatedAt=CreatedAt WHERE 1=0",
                "UPDATE dbo.Courts SET BranchId=BranchId WHERE 1=0",
                "UPDATE dbo.Branches SET CreatedAt=CreatedAt WHERE 1=0",
                "DELETE FROM dbo.Branches WHERE 1=0",
                "DELETE FROM dbo.Courts WHERE 1=0",
                "DELETE FROM dbo.Users WHERE 1=0",
                "UPDATE dbo.ExternalLogins SET ProviderSubject='x' WHERE 1=0",
                "UPDATE dbo.Bookings SET PriceRevision=0 WHERE 1=0",
                "UPDATE dbo.VerificationChallenges SET CodeHash=REPLICATE('A',64) WHERE 1=0",
                "UPDATE dbo.Customers SET TotalPoints=0 WHERE 1=0",
                "UPDATE dbo.Customers SET UserId=NULL, IsWalkIn=0 WHERE 1=0",
                "DELETE FROM dbo.Customers WHERE 1=0",
                "UPDATE dbo.SystemSettings SET Description=NULL WHERE 1=0",
                "DELETE FROM dbo.SystemSettings WHERE 1=0",
                "DELETE FROM dbo.VerificationChallenges WHERE 1=0",
                "DELETE FROM dbo.Customers WHERE 1=0",
                "DELETE FROM dbo.__EFMigrationsHistory WHERE 1=0",
                "DELETE FROM dbo.AuditLogs WHERE 1=0",
                "CREATE TABLE dbo.ForbiddenProbe (Id int)"
            })
            {
                command.CommandText = denied;
                var failure = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
                Assert.Contains(failure.Number, new[] { 229, 230, 262 });
            }
        });

    internal static async Task SeedAsync(AppDbContext db) =>
        await new DatabaseSeeder(new VietnamClock(TimeProvider.System), new PasswordHasher()).SeedAsync(db);

    internal static WebApplicationFactory<Program> Configure(AeroZoneWebApplicationFactory root, string connection,
        TimeProvider? clock = null, Action<IWebHostBuilder>? configure = null) => root.WithWebHostBuilder(builder =>
    {
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["ConnectionStrings:Default"] = connection }));
        if (clock is not null)
            builder.ConfigureServices(services => services.AddSingleton(clock));
        configure?.Invoke(builder);
    });

    internal static HttpClient NewClient(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = Origin, AllowAutoRedirect = false });

    internal static async Task<string> TokenAsync(HttpClient client, string path = "/account/login")
    {
        using var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        var content = await response.Content.ReadAsStringAsync();
        var token = Regex.Match(content, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(token.Success);
        return WebUtility.HtmlDecode(token.Groups[1].Value);
    }

    internal static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string token,
        IEnumerable<KeyValuePair<string, string>> fields) =>
        client.PostAsync(path, new FormUrlEncodedContent(fields.Append(new("__RequestVerificationToken", token))));

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string identifier, bool remember = false,
        string returnUrl = "") => await PostAsync(client, "/account/login", await TokenAsync(client),
            [new("Identifier", identifier), new("Password", FixturePassword), new("RememberMe", remember.ToString()), new("ReturnUrl", returnUrl)]);

    internal static string RedirectPath(HttpResponseMessage response)
    {
        var location = Assert.IsType<Uri>(response.Headers.Location);
        return location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
    }

    internal static string Cookie(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("__Host-aerozone=", StringComparison.Ordinal));

    private sealed class MutableTimeProvider : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }
}

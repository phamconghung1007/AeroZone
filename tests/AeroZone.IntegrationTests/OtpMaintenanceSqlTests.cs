using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Xunit;

namespace AeroZone.IntegrationTests;

[Collection(SqlServerCollection.Name), Trait("Category", "SqlServer")]
public sealed class OtpMaintenanceSqlTests(SqlServerFixture fixture)
{
    [Fact]
    public Task DedicatedPrincipalClosesLeasesAndRetainsLatestTimestamp() => fixture.WithDatabaseAsync(async (db, _) =>
    {
        var time = new MaintenanceClock { Now = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.FromHours(7)) };
        var now = time.Now.DateTime;
        var active = Challenge(now.AddSeconds(-19));
        var abandoned = Challenge(now.AddDays(-3));
        var abandonedAtBoundary = Challenge(now.AddSeconds(-20));
        var recentInvalidation = Challenge(now.AddDays(-3));
        recentInvalidation.InvalidatedAt = now.AddMinutes(-5);
        var eligible = Challenge(now.AddHours(-25));
        eligible.SentAt = now.AddHours(-24).AddMinutes(-15);
        eligible.ExpiresAt = now.AddHours(-24);
        eligible.NextResendAt = eligible.SentAt.Value.AddSeconds(30);
        var stillValid = Challenge(now.AddSeconds(-60));
        stillValid.SentAt = stillValid.CreatedAt;
        stillValid.ExpiresAt = stillValid.CreatedAt.AddMinutes(15);
        stillValid.NextResendAt = stillValid.CreatedAt.AddSeconds(30);
        db.VerificationChallenges.AddRange(active, abandoned, abandonedAtBoundary, recentInvalidation, eligible, stillValid);
        await db.SaveChangesAsync();

        var connection = await fixture.CreateOtpMaintenanceConnectionAsync(db);
        var verifyPermissions = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "verify-otp-maintenance-permissions.sql"));
        await db.Database.ExecuteSqlRawAsync(verifyPermissions);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connection).Options;
        var service = new OtpMaintenance(new PooledDbContextFactory<AppDbContext>(options), time);
        Assert.Equal((2, 1), await service.RunAsync(default));
        var after = await db.VerificationChallenges.AsNoTracking().ToDictionaryAsync(x => x.Id);
        Assert.Equal(now, after[abandoned.Id].InvalidatedAt);
        Assert.Equal(now, after[abandonedAtBoundary.Id].InvalidatedAt);
        Assert.Null(after[active.Id].InvalidatedAt);
        Assert.Null(after[stillValid.Id].InvalidatedAt);
        Assert.Contains(recentInvalidation.Id, after.Keys);
        Assert.DoesNotContain(eligible.Id, after.Keys);
        Assert.Equal((0, 0), await service.RunAsync(default));

        var backlog = Enumerable.Range(0, 65).Select(_ =>
        {
            var row = Challenge(now.AddDays(-3));
            row.InvalidatedAt = now.AddDays(-2);
            return row;
        }).ToArray();
        db.VerificationChallenges.AddRange(backlog);
        await db.SaveChangesAsync();
        Assert.Equal((0, 64), await service.RunAsync(default));
        var restarted = new OtpMaintenance(new PooledDbContextFactory<AppDbContext>(options), time);
        Assert.Equal((0, 1), await restarted.RunAsync(default));
        Assert.Equal((0, 0), await restarted.RunAsync(default));

        await using var maintenance = new AppDbContext(options);
        Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => maintenance.Database.ExecuteSqlRawAsync("DELETE FROM dbo.Bookings WHERE Id = 0;"))).Number);
        Assert.Equal(230, (await Assert.ThrowsAsync<SqlException>(() => maintenance.Database.ExecuteSqlRawAsync("UPDATE dbo.VerificationChallenges SET FailedAttempts = 1 WHERE Id = 0;"))).Number);
        var runtime = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
        await using var app = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(runtime).Options);
        Assert.Equal(229, (await Assert.ThrowsAsync<SqlException>(() => app.Database.ExecuteSqlRawAsync("DELETE FROM dbo.VerificationChallenges WHERE Id = 0;"))).Number);
    });

    private static VerificationChallenge Challenge(DateTime created) => new()
    {
        Destination = "otp-fixture@example.invalid", Channel = VerificationChannel.Email, Purpose = VerificationPurpose.Register,
        FlowHash = Guid.NewGuid().ToString("N").ToUpperInvariant() + new string('A', 32), OperationHash = new string('B', 64),
        CodeHash = new string('C', 64), KeyVersion = "fixture", CreatedAt = created
    };

    private sealed class MaintenanceClock : IClock
    {
        public DateTimeOffset Now { get; init; }
    }
}

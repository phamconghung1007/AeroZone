using System.Diagnostics;
using System.Globalization;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Bookings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    [Fact]
    public Task WorkerDrainsMoreThanOneBatchAtStartupPastMalformedCandidate() => fixture.WithDatabaseAsync(async (db, _) =>
    {
        await SeedAsync(db);
        var clock = new ScheduleClock();
        var day = clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).Date.AddDays(-1);
        var customerId = await db.Customers.Where(x => !x.IsWalkIn).OrderBy(x => x.Id).Select(x => x.Id).FirstAsync();
        var user = await db.Users.FirstAsync(x => x.Username == "staff1_1");
        var courtId = await db.Courts.Where(x => x.BranchId == user.BranchId).OrderBy(x => x.Id).Select(x => x.Id).FirstAsync();
        var malformed = NewBooking(courtId, customerId, user.Id, day.AddHours(10), day.AddHours(11), BookingStatus.Pending);
        malformed.PaidAmount = 1;
        db.Bookings.Add(malformed);
        await db.SaveChangesAsync();

        var due = Enumerable.Range(1, 70).Select(offset =>
            NewBooking(courtId, customerId, user.Id, day.AddDays(-offset).AddHours(10), day.AddDays(-offset).AddHours(11),
                BookingStatus.Pending)).ToArray();
        db.Bookings.AddRange(due);
        await db.SaveChangesAsync();
        var ids = due.Select(x => x.Id).Order().ToArray();
        Assert.True(malformed.Id < ids[0]);

        var connection = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
        var config = new Dictionary<string, string?> { ["Workers:Enabled"] = "true" };
        using var root = new AeroZoneWebApplicationFactory();
        using var enabled = Configure(root, connection, clock, builder =>
            builder.ConfigureAppConfiguration((_, settings) => settings.AddInMemoryCollection(config)));
        var start = Stopwatch.StartNew();
        using var client = NewClient(enabled);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        while (await db.Bookings.CountAsync(x => ids.Contains(x.Id) && x.Status == BookingStatus.Cancelled, deadline.Token) != ids.Length)
            await Task.Delay(100, deadline.Token);

        output.WriteLine(FormattableString.Invariant($"worker startup backlog; cancelled={ids.Length}; malformed=1; elapsedMs={start.Elapsed.TotalMilliseconds:F2}"));
        var audited = await db.AuditLogs.Where(x => x.Action == SqlBookingMaintenance.ExpiryAction)
            .OrderBy(x => x.Id).Select(x => x.EntityId).ToArrayAsync(deadline.Token);
        Assert.Equal(ids.Select(id => id.ToString(CultureInfo.InvariantCulture)), audited);
        Assert.Equal(BookingStatus.Pending, await db.Bookings.Where(x => x.Id == malformed.Id).Select(x => x.Status).SingleAsync(deadline.Token));
        Assert.False(await db.RefundRequests.AnyAsync(deadline.Token));
    });

    [Fact]
    public Task WorkerStartupHonorsConfigurationAndRestartDoesNotRepeat() => fixture.WithDatabaseAsync(async (db, _) =>
    {
        await SeedAsync(db);
        var clock = new ScheduleClock();
        var now = clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime;
        var customer = await db.Customers.Where(x => !x.IsWalkIn).OrderBy(x => x.Id).FirstAsync();
        var user = await db.Users.FirstAsync(x => x.Username == "staff1_1");
        var court = await db.Courts.Where(x => x.BranchId == user.BranchId).OrderBy(x => x.Id).FirstAsync();
        var due = NewBooking(court.Id, customer.Id, user.Id, now.Date.AddDays(-1).AddHours(10),
            now.Date.AddDays(-1).AddHours(11), BookingStatus.Pending);
        var brokenLedger = NewBooking(court.Id, customer.Id, user.Id, now.Date.AddDays(-1).AddHours(8),
            now.Date.AddDays(-1).AddHours(9), BookingStatus.Pending);
        brokenLedger.PaidAmount = 1;
        db.Bookings.AddRange(brokenLedger, due);
        await db.SaveChangesAsync();
        var connection = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
        using (var root = new AeroZoneWebApplicationFactory())
        using (var disabled = Configure(root, connection, clock))
        using (var client = NewClient(disabled))
        {
            using var health = await client.GetAsync("/health/ready");
            health.EnsureSuccessStatusCode();
            Assert.Equal(BookingStatus.Pending, await db.Bookings.Where(x => x.Id == due.Id).Select(x => x.Status).SingleAsync());
        }

        var config = new Dictionary<string, string?> { ["Workers:Enabled"] = "true" };
        for (var restart = 0; restart < 2; restart++)
        {
            var start = Stopwatch.StartNew();
            using var root = new AeroZoneWebApplicationFactory();
            using var enabled = Configure(root, connection, clock, builder =>
                builder.ConfigureAppConfiguration((_, settings) => settings.AddInMemoryCollection(config)));
            using var client = NewClient(enabled);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (await db.Bookings.Where(x => x.Id == due.Id).Select(x => x.Status).SingleAsync(deadline.Token) != BookingStatus.Cancelled)
                await Task.Delay(50, deadline.Token);
            if (restart == 0)
                output.WriteLine(FormattableString.Invariant($"worker startup to SQL-confirmed expiry; elapsedMs={start.Elapsed.TotalMilliseconds:F2}"));
            Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Action == SqlBookingMaintenance.ExpiryAction, deadline.Token));
            Assert.Equal(BookingStatus.Pending, await db.Bookings.Where(x => x.Id == brokenLedger.Id).Select(x => x.Status).SingleAsync(deadline.Token));
        }
    });
}

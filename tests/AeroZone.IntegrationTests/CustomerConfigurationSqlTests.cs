using System.Diagnostics;
using System.Data.Common;
using System.Net;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Security;
using AeroZone.Infrastructure.Time;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed class CustomerConfigurationSqlTests(SqlServerFixture fixture)
{
    [Fact]
    public Task OperationsScopeIsAppliedBeforePagingAndExactLookupDoesNotGrantDetail() => RunAsync(async (db, host, _) =>
    {
        using var staff = NewClient(host);
        using var manager = NewClient(host);
        using var admin = NewClient(host);
        using var customer = NewClient(host);
        await LoginAsync(staff, "staff1_1");
        await LoginAsync(manager, "manager1");
        await LoginAsync(admin, "admin");
        await LoginAsync(customer, "customer1");
        const string path = "/ops/customers";
        var ownBranch = (await db.Users.SingleAsync(x => x.Username == "staff1_1")).BranchId!.Value;
        var otherBranch = await db.Branches.Where(x => x.Id != ownBranch).Select(x => x.Id).FirstAsync();
        var root = await db.MembershipTiers.SingleAsync(x => x.MinPoints == 0);
        var foreign = new Customer
        {
            FullName = "Outside fixture", PhoneNumber = "0900099712", OriginBranchId = otherBranch,
            MembershipTierId = root.Id, IsActive = true, CreatedAt = new DateTime(2026, 12, 3, 9, 0, 0)
        };
        db.Customers.Add(foreign);
        await db.SaveChangesAsync();
        var list = await staff.GetStringAsync($"{path}?branchId={otherBranch}&Search=Outside");
        Assert.DoesNotContain(foreign.FullName, list);
        Assert.Contains("0 hồ sơ", list);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync($"{path}/{foreign.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/manage/tiers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/manage/settings")).StatusCode);
        Assert.Contains(foreign.FullName, await admin.GetStringAsync($"{path}/{foreign.Id}"));
        var token = await TokenAsync(staff, path);
        using var lookup = await PostAsync(staff, path + "/lookup", token, [new("phone", "+84900099712")]);
        lookup.EnsureSuccessStatusCode();
        var match = WebUtility.HtmlDecode(await lookup.Content.ReadAsStringAsync());
        Assert.Contains("O… f…", match);
        Assert.DoesNotContain(foreign.FullName, match);
        Assert.DoesNotContain(foreign.PhoneNumber, match);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync($"{path}/{foreign.Id}")).StatusCode);
        using var partial = await PostAsync(staff, path + "/lookup", token, [new("phone", "0900099")]);
        Assert.Equal(HttpStatusCode.BadRequest, partial.StatusCode);
        var court = await db.Courts.Where(x => x.BranchId == ownBranch).Select(x => x.Id).FirstAsync();
        await AddBookingAsync(db, foreign, court);
        Assert.Contains(foreign.FullName, await staff.GetStringAsync($"{path}/{foreign.Id}"));
    });

    [Fact]
    public Task CounterAndDeactivationProtectLinksWalkInAndOpenFinancialSources() => RunAsync(async (db, host, _) =>
    {
        using var admin = NewClient(host);
        await LoginAsync(admin, "admin");
        const string path = "/ops/customers";
        var token = await TokenAsync(admin, path + "/create");
        KeyValuePair<string, string>[] input = [new("name", "Counter fixture"), new("phone", "+84900099713")];
        using var reserved = await PostAsync(admin, path + "/create", token, input.Append(new("TotalPoints", "999")));
        Assert.Equal(HttpStatusCode.BadRequest, reserved.StatusCode);
        var competing = await Task.WhenAll(PostAsync(admin, path + "/create", token, input),
            PostAsync(admin, path + "/create", token, input));
        using var created = Assert.Single(competing, x => x.StatusCode == HttpStatusCode.Redirect);
        using var rejected = Assert.Single(competing, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(path, RedirectPath(created));
        var counter = await db.Customers.AsNoTracking().SingleAsync(x => x.PhoneNumber == "0900099713");
        Assert.Null(counter.UserId);
        Assert.Null(counter.PhoneVerifiedAt);
        Assert.Equal(0, counter.TotalPoints);
        Assert.Equal(0, (await db.MembershipTiers.SingleAsync(x => x.Id == counter.MembershipTierId)).MinPoints);
        using var duplicate = await PostAsync(admin, path + "/create", token, input);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var linked = await db.Customers.FirstAsync(x => x.UserId != null);
        using var overwrite = await PostAsync(admin, $"{path}/{linked.Id}", token,
            [new("name", "Updated linked"), new("email", ""), new("version", Convert.ToBase64String(linked.RowVersion))]);
        Assert.Equal(HttpStatusCode.Conflict, overwrite.StatusCode);
        var walkIn = await db.Customers.SingleAsync(x => x.IsWalkIn);
        using var walkInRejection = await PostAsync(admin, $"{path}/{walkIn.Id}/deactivate", token,
            [new("version", Convert.ToBase64String(walkIn.RowVersion))]);
        Assert.Equal(HttpStatusCode.Conflict, walkInRejection.StatusCode);

        var deactivatePath = $"{path}/{linked.Id}/deactivate";
        KeyValuePair<string, string>[] version = [new("version", Convert.ToBase64String(linked.RowVersion))];
        Booking booking;
        await using (var writer = await db.Database.BeginTransactionAsync())
        {
            await SqlAuthenticationService.LockAsync(db, [$"AeroZone:Customer:{linked.Id}"], default);
            booking = await AddBookingAsync(db, linked, await db.Courts.Select(x => x.Id).FirstAsync());
            var request = PostAsync(admin, deactivatePath, token, version);
            var waited = await WaitForApplicationLockAsync(db, request);
            await writer.CommitAsync();
            using var blockedBooking = await request;
            Assert.True(waited);
            Assert.Equal(HttpStatusCode.Conflict, blockedBooking.StatusCode);
        }
        booking.Status = BookingStatus.Cancelled;
        booking.CancelledAt = booking.CreatedAt;
        booking.CancelReason = "Fixture";
        var bank = new BankTransaction
        {
            BookingId = booking.Id, Provider = "Fixture", ProviderTxnId = "fixture-customer-refund",
            AccountNumber = "001122", Amount = 100, IsIncoming = true, PayloadHash = new string('A', 64),
            TransactionTime = booking.CreatedAt, ReceivedAt = booking.CreatedAt, Status = BankTxnStatus.Received
        };
        db.BankTransactions.Add(bank);
        var refund = new RefundRequest
        {
            BookingId = booking.Id, Amount = 100, Reason = "Fixture", Status = RefundStatus.Pending, RequestedAt = booking.CreatedAt
        };
        db.RefundRequests.Add(refund);
        await db.SaveChangesAsync();
        using var bookingRefund = await PostAsync(admin, deactivatePath, token, version);
        Assert.Equal(HttpStatusCode.Conflict, bookingRefund.StatusCode);
        refund.BookingId = null;
        refund.BankTransactionId = bank.Id;
        await db.SaveChangesAsync();
        using var bankRefund = await PostAsync(admin, deactivatePath, token, version);
        Assert.Equal(HttpStatusCode.Conflict, bankRefund.StatusCode);
        db.RefundRequests.Remove(refund);
        await db.SaveChangesAsync();
        using var deactivated = await PostAsync(admin, deactivatePath, token, version);
        Assert.Equal(path, RedirectPath(deactivated));
        Assert.False((await db.Customers.AsNoTracking().SingleAsync(x => x.Id == linked.Id)).IsActive);
        Assert.False((await db.Users.AsNoTracking().SingleAsync(x => x.Id == linked.UserId)).IsActive);
        Assert.Equal(booking.ContactPhone, (await db.Bookings.AsNoTracking().SingleAsync(x => x.Id == booking.Id)).ContactPhone);
        Assert.Contains("Customer.Deactivated", await db.AuditLogs.Where(x => x.Outcome == AuditOutcome.Succeeded)
            .Select(x => x.Action).ToArrayAsync());
    });

    [Fact]
    public Task TierAndSettingsWritesUseScopedPermissionsVersionsAndCurrentLoginPolicy() => RunAsync(async (db, host, clock) =>
    {
        using var admin = NewClient(host);
        await LoginAsync(admin, "admin");
        var tierToken = await TokenAsync(admin, "/manage/tiers/create");
        var root = await db.MembershipTiers.SingleAsync(x => x.MinPoints == 0);
        using var deleteRoot = await PostAsync(admin, $"/manage/tiers/{root.Id}/delete", tierToken,
            [new("version", Convert.ToBase64String(root.RowVersion))]);
        Assert.Equal(HttpStatusCode.Conflict, deleteRoot.StatusCode);
        KeyValuePair<string, string>[] Tier(string discount) =>
            [new("name", "Fixture top"), new("minPoints", "2000000000"), new("discountPercent", discount)];
        using var decreasing = await PostAsync(admin, "/manage/tiers/create", tierToken, Tier("0"));
        Assert.Equal(HttpStatusCode.Conflict, decreasing.StatusCode);
        var tierRace = await Task.WhenAll(PostAsync(admin, "/manage/tiers/create", tierToken, Tier("100")),
            PostAsync(admin, "/manage/tiers/create", tierToken, Tier("100")));
        using var created = Assert.Single(tierRace, x => x.StatusCode == HttpStatusCode.Redirect);
        using var duplicate = Assert.Single(tierRace, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("/manage/tiers", RedirectPath(created));
        var tier = await db.MembershipTiers.SingleAsync(x => x.Name == "Fixture top");
        using var staff = NewClient(host);
        await LoginAsync(staff, "staff1_1");
        const string counterPath = "/ops/customers/create";
        var counterToken = await TokenAsync(staff, counterPath);
        var deletion = PostAsync(admin, $"/manage/tiers/{tier.Id}/delete", tierToken,
            [new("version", Convert.ToBase64String(tier.RowVersion))]);
        var creation = PostAsync(staff, counterPath, counterToken, [new("name", "Counter during tier deletion"), new("phone", "0900099714")]);
        await Task.WhenAll(deletion, creation);
        using var deleted = await deletion;
        using var counter = await creation;
        Assert.Equal("/manage/tiers", RedirectPath(deleted));
        Assert.Equal("/ops/customers", RedirectPath(counter));
        Assert.Equal(root.Id, (await db.Customers.SingleAsync(x => x.PhoneNumber == "0900099714")).MembershipTierId);
        Assert.False(await db.MembershipTiers.AnyAsync(x => x.Id == tier.Id));

        using var scope = host.Services.CreateScope();
        var preview = scope.ServiceProvider.GetRequiredService<ISettingsPreview>();
        var original = (await preview.ReadAsync(default)).Data!;
        var rows = await db.SystemSettings.AsNoTracking().ToArrayAsync();
        var settingsToken = await TokenAsync(admin, "/manage/settings");
        IEnumerable<KeyValuePair<string, string>> Settings(string duration) => rows.SelectMany(row => new KeyValuePair<string, string>[]
        {
            new(row.Key, row.Key switch
            {
                "MinDurationMinutes" => duration, "LoginMaxAttempts" => "3", "LoginLockoutMinutes" => "17", _ => row.Value
            }),
            new($"version.{row.Key}", Convert.ToBase64String(row.RowVersion))
        });
        using var invalid = await PostAsync(admin, "/manage/settings", settingsToken, Settings("90"));
        Assert.Equal(HttpStatusCode.Conflict, invalid.StatusCode);
        Assert.Equal(original, (await preview.ReadAsync(default)).Data);
        var settingRace = await Task.WhenAll(PostAsync(admin, "/manage/settings", settingsToken, Settings("60")),
            PostAsync(admin, "/manage/settings", settingsToken, Settings("60")));
        using var updated = Assert.Single(settingRace, x => x.StatusCode == HttpStatusCode.Redirect);
        using var stale = Assert.Single(settingRace, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("/manage/settings", RedirectPath(updated));
        Assert.Equal(17, (await preview.ReadAsync(default)).Data!.LoginLockoutMinutes);
        var auth = scope.ServiceProvider.GetRequiredService<IAccountAuthentication>();
        await using (var writer = await db.Database.BeginTransactionAsync())
        {
            await SqlAuthenticationService.LockAsync(db, [SystemConfigurationLocks.Settings], default);
            Assert.Equal(1, await db.SystemSettings.Where(x => x.Key == "LoginLockoutMinutes")
                .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Value, "19")));
            Assert.Equal(17, (await preview.ReadAsync(default)).Data!.LoginLockoutMinutes);
            var login = auth.LoginAsync("manager1", "wrong-fixture-password", Guid.NewGuid(), default);
            var waited = await WaitForApplicationLockAsync(db, login);
            await writer.CommitAsync();
            Assert.True(waited);
            Assert.False((await login).IsSuccess);
        }
        for (var attempt = 0; attempt < 2; attempt++)
            Assert.False((await auth.LoginAsync("manager1", "wrong-fixture-password", Guid.NewGuid(), default)).IsSuccess);
        var manager = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "manager1");
        Assert.Equal(3, manager.FailedLoginCount);
        Assert.InRange(manager.LockoutEnd!.Value, clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime.AddMinutes(19).AddSeconds(-1),
            clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime.AddMinutes(19).AddSeconds(1));
        clock.Advance(60);
        Assert.Equal(19, (await preview.ReadAsync(default)).Data!.LoginLockoutMinutes);
    });

    [Fact]
    public Task InFlightPreviewCannotPublishStaleSettingsAfterSave() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var runtime = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            var admin = await db.Users.AsNoTracking().SingleAsync(user => user.Username == "admin");
            var clock = new TestClock();
            var interceptor = new PauseSettingsRead();
            var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(runtime).AddInterceptors(interceptor).Options;
            using var cache = new SettingsPreviewCache(clock);
            var store = new ManagementStore(new PooledDbContextFactory<AppDbContext>(options), new SettingsActor(admin), new VietnamClock(clock));
            var settings = new SettingsAdministration(store, cache);
            var rows = (await settings.ListAsync(default)).Data!;
            var original = int.Parse(rows.Single(row => row.Key == "LoginLockoutMinutes").Value, System.Globalization.CultureInfo.InvariantCulture);
            var updated = original == 17 ? "18" : "17";
            var input = rows.Select(row => row.Key == "LoginLockoutMinutes" ? row with { Value = updated } : row).ToArray();

            interceptor.Arm();
            var read = settings.ReadAsync(default);
            Task<AeroZone.Application.Common.Result<int>>? write = null;
            try
            {
                await interceptor.Entered.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(0, cache.Gate.CurrentCount);
                write = settings.SaveAsync(input, Guid.NewGuid(), default);
                Assert.False(write.IsCompleted);
            }
            finally
            {
                interceptor.Release();
            }
            Assert.Equal(original, (await read).Data!.LoginLockoutMinutes);
            Assert.True((await write!).IsSuccess);
            Assert.Null(cache.Current);
            Assert.Equal(updated, (await settings.ReadAsync(default)).Data!.LoginLockoutMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        });

    private sealed class PauseSettingsRead : DbCommandInterceptor
    {
        private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int armed;
        internal Task Entered => entered.Task;
        internal void Arm() => Interlocked.Exchange(ref armed, 1);
        internal void Release() => resume.TrySetResult();

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("[SystemSettings]", StringComparison.Ordinal) && Interlocked.Exchange(ref armed, 0) == 1)
            {
                entered.TrySetResult();
                await resume.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    private sealed class SettingsActor(User user) : ICurrentUser
    {
        public CurrentUserIdentity Identity { get; } = new(user.Id, user.Username, user.Role, user.BranchId, null);
        public string SecurityStamp { get; } = user.SecurityStamp;
    }

    private Task RunAsync(Func<AppDbContext, WebApplicationFactory<Program>, TestClock, Task> test) =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var connection = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            using var root = new AeroZoneWebApplicationFactory();
            var clock = new TestClock();
            using var host = Configure(root, connection, clock);
            await test(db, host, clock);
        });

    private static async Task LoginAsync(HttpClient client, string name)
    {
        using var response = await PostAsync(client, "/account/login", await TokenAsync(client),
            [new("Identifier", name), new("Password", FixturePassword)]);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    private static async Task<bool> WaitForApplicationLockAsync(AppDbContext db, Task pending)
    {
        var deadline = Stopwatch.StartNew();
        while (!pending.IsCompleted && deadline.Elapsed < TimeSpan.FromSeconds(2.5))
        {
            var waiting = await db.Database.SqlQuery<int>($"""
                SELECT COUNT(*) AS [Value] FROM sys.dm_tran_locks
                WHERE resource_type = 'APPLICATION' AND request_status = 'WAIT' AND resource_database_id = DB_ID()
                """).SingleAsync();
            if (waiting > 0) return true;
            await Task.Delay(25);
        }
        return false;
    }

    private static async Task<Booking> AddBookingAsync(AppDbContext db, Customer customer, int court)
    {
        var now = new DateTime(2026, 12, 3, 9, 0, 0);
        var creator = customer.UserId ?? await db.Users.Where(x => x.Username == "staff1_1").Select(x => x.Id).SingleAsync();
        var booking = new Booking
        {
            BookingCode = "AZ-009-FIXTURE", CourtId = court, CustomerId = customer.Id,
            StartTime = now.AddDays(1), EndTime = now.AddDays(1).AddHours(1), CreatedAt = now, CreatedByUserId = creator,
            DepositPercentSnapshot = 30, DepositDeadlineHoursSnapshot = 2, FreeCancelHoursSnapshot = 24,
            NoShowGraceMinutesSnapshot = 30, BankTransferGraceMinutesSnapshot = 10, PriceRevision = 1,
            BookingType = BookingType.Single, Channel = customer.UserId is null ? BookingChannel.Counter : BookingChannel.Online,
            Status = BookingStatus.Confirmed,
            ContactName = "Isolated fixture", ContactPhone = "0900000010"
        };
        db.Bookings.Add(booking);
        await db.SaveChangesAsync();
        return booking;
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        internal void Advance(int seconds) => now = now.AddSeconds(seconds);
    }
}

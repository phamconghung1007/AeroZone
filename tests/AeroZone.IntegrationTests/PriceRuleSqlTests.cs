using System.Data;
using System.Data.Common;
using System.Net;
using System.Text.Json;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Persistence.Seeding;
using AeroZone.Infrastructure.Security;
using AeroZone.Infrastructure.Time;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed class PriceRuleSqlTests(SqlServerFixture fixture)
{
    private const string Editor = "/manage/price-rules";
    private const string Action = "PriceRule.Replaced";

    [Fact]
    public Task EditorEnforcesRolesCsrfAndUatGapWhilePublicPageShowsOnlyCommittedPrices() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var runtime = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            using var root = new AeroZoneWebApplicationFactory();
            using var host = Configure(root, runtime);
            using var guest = NewClient(host);
            Assert.Equal(HttpStatusCode.Redirect, (await guest.GetAsync(Editor)).StatusCode);
            var publicHtml = WebUtility.HtmlDecode(await guest.GetStringAsync("/prices"));
            Assert.Contains("24:00", publicHtml);
            Assert.Contains("80.000 ₫/giờ", publicHtml);
            Assert.DoesNotContain("name=\"version\"", publicHtml);
            foreach (var username in new[] { "manager1", "staff1_1", "customer1" })
            {
                using var role = NewClient(host);
                await LoginAsync(role, username);
                Assert.Equal(HttpStatusCode.Forbidden, (await role.GetAsync(Editor)).StatusCode);
                using var denied = await PostAsync(role, Editor, await TokenAsync(role, username == "customer1" ? "/account/profile" : "/ops/schedule"), []);
                Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await role.GetAsync("/prices")).StatusCode);
            }
            using var admin = NewClient(host);
            await LoginAsync(admin, "admin");
            var original = await SnapshotAsync(db);
            var actor = await db.Users.AsNoTracking().SingleAsync(user => user.Username == "admin");
            var service = Service(runtime, actor);
            var version = (await service.LoadAsync(DayType.Weekday, default)).Data!.Version;
            var token = await TokenAsync(admin, Editor);
            KeyValuePair<string, string>[] Repeated(PriceDraftRow[] rows, string? expected = null) =>
                [new("day", "Weekday"), new("version", expected ?? version), .. rows.SelectMany(row =>
                    new KeyValuePair<string, string>[]
                    {
                        new("rowDayType", row.DayType), new("startMinute", row.StartMinute),
                        new("endMinute", row.EndMinute), new("pricePerHour", row.PricePerHour)
                    })];
            var valid = Repeated(Draft("81234"));
            using var csrf = await admin.PostAsync(Editor, new FormUrlEncodedContent(valid));
            Assert.Equal(HttpStatusCode.BadRequest, csrf.StatusCode);
            using var massAssignment = await PostAsync(admin, Editor, token, valid.Append(new("IsActive", "false")));
            Assert.Equal(HttpStatusCode.BadRequest, massAssignment.StatusCode);
            using var injectedId = await PostAsync(admin, Editor, token, valid.Append(new("Id", "1")));
            Assert.Equal(HttpStatusCode.BadRequest, injectedId.StatusCode);
            using var missingVersion = await PostAsync(admin, Editor, token, valid.Where(field => field.Key != "version"));
            Assert.Equal(HttpStatusCode.BadRequest, missingVersion.StatusCode);
            using var mixedDay = await PostAsync(admin, Editor, token, valid.Select(field =>
                field.Key == "rowDayType" ? new("rowDayType", "Weekend") : field));
            Assert.Equal(HttpStatusCode.BadRequest, mixedDay.StatusCode);
            using var numericDay = await PostAsync(admin, Editor, token,
                valid.Select(field => field.Key == "day" ? new("day", "1") : field));
            Assert.Equal(HttpStatusCode.BadRequest, numericDay.StatusCode);
            using var invalidDay = await PostAsync(admin, Editor, token,
                valid.Select(field => field.Key == "day" ? new("day", "Holiday") : field));
            Assert.Equal(HttpStatusCode.BadRequest, invalidDay.StatusCode);
            using var gap = await PostAsync(admin, Editor, token, Repeated(
                [new("Weekday", "360", "1020", "80000"), new("Weekday", "1080", "1260", "120000"), new("Weekday", "1260", "1440", "80000")]));
            Assert.Equal(HttpStatusCode.Conflict, gap.StatusCode);
            Assert.True(gap.Headers.CacheControl!.NoStore);
            Assert.Contains("17:00–18:00", WebUtility.HtmlDecode(await gap.Content.ReadAsStringAsync()));
            Assert.Equal(original, await SnapshotAsync(db));
            Assert.False(await db.AuditLogs.AnyAsync(audit => audit.Action == Action && audit.Outcome == AuditOutcome.Succeeded));
            Assert.True(await db.AuditLogs.AnyAsync(audit => audit.Action == Action && audit.Outcome == AuditOutcome.Denied));
            using var saved = await PostAsync(admin, Editor, token, valid);
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            publicHtml = WebUtility.HtmlDecode(await guest.GetStringAsync("/prices"));
            Assert.Contains("81.234 ₫/giờ", publicHtml);
            Assert.DoesNotContain("120.000 ₫/giờ", publicHtml);
            using var stale = await PostAsync(admin, Editor, token, valid);
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Contains("81234", await stale.Content.ReadAsStringAsync());
            Assert.Equal(1, await db.AuditLogs.CountAsync(audit => audit.Action == Action && audit.Outcome == AuditOutcome.Succeeded));

            var oneBand = (await service.LoadAsync(DayType.Weekday, default)).Data!;
            var allSlots = Enumerable.Range(12, 36).Select(slot => new PriceDraftRow("Weekday",
                (slot * 30).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ((slot + 1) * 30).ToString(System.Globalization.CultureInfo.InvariantCulture), "81234")).ToArray();
            using var fullForm = await PostAsync(admin, Editor, token, Repeated(allSlots, oneBand.Version));
            Assert.Equal(HttpStatusCode.Redirect, fullForm.StatusCode);
            Assert.Equal(36, await db.PriceRules.CountAsync(row => row.DayType == DayType.Weekday && row.IsActive));

            await db.PriceRules.Where(row => row.DayType == DayType.Weekend).ExecuteUpdateAsync(update => update.SetProperty(row => row.IsActive, false));
            using var unavailable = await guest.GetAsync("/prices");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.DoesNotContain("81.234", await unavailable.Content.ReadAsStringAsync());
            var beforeDenied = await SnapshotAsync(db);
            var current = (await service.LoadAsync(DayType.Weekday, default)).Data!;
            Assert.False((await service.ReplaceAsync(DayType.Weekday, current.Version, Draft("85600"), Guid.NewGuid(), default)).IsSuccess);
            Assert.Equal(beforeDenied, await SnapshotAsync(db));
        });

    [Fact]
    public Task ReplacementUsesSerializableLockAndRejectsConcurrentStaleAndAbaVersions() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var runtime = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            var admin = await db.Users.AsNoTracking().SingleAsync(user => user.Username == "admin");
            var second = new User
            {
                Username = "price-admin-test", FullName = "Price admin", Role = Role.Admin, IsActive = true,
                CreatedAt = admin.CreatedAt, SecurityStamp = admin.SecurityStamp, PasswordHash = admin.PasswordHash
            };
            db.Users.Add(second);
            await db.SaveChangesAsync();
            var manager = await db.Users.AsNoTracking().SingleAsync(user => user.Username == "manager1");
            var first = Service(runtime, admin);
            var secondService = Service(runtime, second);
            var blocked = Service(runtime, manager);
            var original = (await first.LoadAsync(DayType.Weekday, default)).Data!;
            Assert.Equal(original.Version, (await secondService.LoadAsync(DayType.Weekday, default)).Data!.Version);
            Assert.Equal("MANAGE_FORBIDDEN", (await blocked.LoadAsync(DayType.Weekday, default)).Error!.Code);
            Assert.Equal("MANAGE_FORBIDDEN", (await blocked.ReplaceAsync(DayType.Weekday, original.Version, Draft("0"), Guid.NewGuid(), default)).Error!.Code);
            var weekend = await db.PriceRules.Where(row => row.DayType == DayType.Weekend).AsNoTracking().OrderBy(row => row.Id).ToArrayAsync();
            await using (var futureReader = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
            {
                await SqlAuthenticationService.LockAsync(db, [SystemConfigurationLocks.Settings, SystemConfigurationLocks.Prices,
                    SystemConfigurationLocks.Tiers], default, shared: true);
                var a = first.ReplaceAsync(DayType.Weekday, original.Version, Draft("0"), Guid.NewGuid(), default);
                var b = secondService.ReplaceAsync(DayType.Weekday, original.Version, Draft("80001"), Guid.NewGuid(), default);
                var waits = await WaitForLocksAsync(db, 2);
                await futureReader.CommitAsync();
                var results = await Task.WhenAll(a, b);
                Assert.True(waits);
                Assert.Single(results, result => result.IsSuccess);
                Assert.Single(results, result => result.Error?.Code == "MANAGE_STALE");
            }
            var replacement = (await first.LoadAsync(DayType.Weekday, default)).Data!;
            var band = Assert.Single(replacement.Bands);
            Assert.Contains(band.PricePerHour, new[] { 0m, 80001m });
            Assert.Equal(JsonSerializer.Serialize(weekend), JsonSerializer.Serialize(await db.PriceRules.AsNoTracking()
                .Where(row => row.DayType == DayType.Weekend).OrderBy(row => row.Id).ToArrayAsync()));
            var audit = await db.AuditLogs.AsNoTracking().SingleAsync(row => row.Action == Action && row.Outcome == AuditOutcome.Succeeded);
            Assert.Contains("Weekday", audit.OldValues);
            Assert.Contains("\"Rules\"", audit.NewValues);
            Assert.NotNull(audit.UserId);
            Assert.NotNull(audit.CorrelationId);
            Assert.True((await first.ReplaceAsync(DayType.Weekday, replacement.Version,
                original.Bands.Select(AeroZone.Application.PriceCoverageValidator.Draft).ToArray(), Guid.NewGuid(), default)).IsSuccess);
            var restored = (await first.LoadAsync(DayType.Weekday, default)).Data!;
            Assert.Equal(original.Bands.ToArray(), restored.Bands.ToArray());
            Assert.NotEqual(original.Version, restored.Version);
            Assert.Equal("MANAGE_STALE", (await secondService.ReplaceAsync(DayType.Weekday, original.Version,
                Draft("90000"), Guid.NewGuid(), default)).Error!.Code);
            Assert.Equal(2, await db.AuditLogs.CountAsync(audit => audit.Action == Action && audit.Outcome == AuditOutcome.Succeeded));
            Assert.True((await first.ReplaceAsync(DayType.Weekday, restored.Version,
                restored.Bands.Select(AeroZone.Application.PriceCoverageValidator.Draft).ToArray(), Guid.NewGuid(), default)).IsSuccess);
            var sameValues = (await first.LoadAsync(DayType.Weekday, default)).Data!;
            Assert.Equal(restored.Bands.ToArray(), sameValues.Bands.ToArray());
            Assert.NotEqual(restored.Version, sameValues.Version);
        });

    [Fact]
    public Task PriceLockTimeoutRetriesWithFreshTransactionAndPreservesCommittedSetWhileWaiting() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var runtime = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            var admin = await db.Users.AsNoTracking().SingleAsync(user => user.Username == "admin");
            var normal = Service(runtime, admin);
            var loaded = (await normal.LoadAsync(DayType.Weekday, default)).Data!;
            var before = await SnapshotAsync(db);
            var observation = new PriceLockObserver();
            var writer = Service(runtime, admin, observation);
            await using var blocker = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await SqlAuthenticationService.LockAsync(db, [SystemConfigurationLocks.Prices], default, shared: true);
            var pending = writer.ReplaceAsync(DayType.Weekday, loaded.Version, Draft("80001"), Guid.NewGuid(), default);
            try
            {
                await observation.FirstTimeout.WaitAsync(TimeSpan.FromSeconds(12));
                Assert.Equal(before, await SnapshotAsync(db));
                Assert.False(await db.AuditLogs.AnyAsync(row => row.Action == Action));
            }
            finally
            {
                await blocker.CommitAsync();
            }
            Assert.True((await pending).IsSuccess);
            Assert.Equal(2, observation.Attempts.Count);
            Assert.Equal(2, observation.Attempts.Select(attempt => attempt.Context).Distinct().Count());
            Assert.Equal(2, observation.Attempts.Select(attempt => attempt.Transaction).Distinct().Count());
            Assert.Equal(80001m, Assert.Single((await normal.LoadAsync(DayType.Weekday, default)).Data!.Bands).PricePerHour);
        });

    [Fact]
    public Task FailuresAfterDeactivateOrInsertRollbackAndReadersWaitForCommittedSet() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var runtime = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            var admin = await db.Users.AsNoTracking().SingleAsync(user => user.Username == "admin");
            var normal = Service(runtime, admin);
            var original = await SnapshotAsync(db);
            var committed = (await normal.ReadAsync(default)).Data!.ToArray();
            var version = (await normal.LoadAsync(DayType.Weekday, default)).Data!.Version;
            foreach (var saveNumber in new[] { 1, 2 })
            {
                var fault = new PauseAfterSave(saveNumber);
                var failing = Service(runtime, admin, fault);
                var write = failing.ReplaceAsync(DayType.Weekday, version, Draft("80001"), Guid.NewGuid(), default);
                Task<AeroZone.Application.Common.Result<IReadOnlyList<PriceBand>>>? read = null;
                try
                {
                    await fault.Entered.WaitAsync(TimeSpan.FromSeconds(10));
                    Assert.Equal(IsolationLevel.Serializable, fault.Isolation);
                    read = normal.ReadAsync(default);
                    Assert.True(await WaitForLocksAsync(db, 1));
                    Assert.False(read.IsCompleted);
                }
                finally { fault.Release(); }
                Assert.Equal("MANAGE_WRITE_UNAVAILABLE", (await write).Error!.Code);
                Assert.Equal(committed, (await read!).Data!.ToArray());
                Assert.Equal(original, await SnapshotAsync(db));
            }
            Assert.Equal(2, await db.AuditLogs.CountAsync(audit => audit.Action == Action && audit.Outcome == AuditOutcome.Failed));
            Assert.False(await db.AuditLogs.AnyAsync(audit => audit.Action == Action && audit.Outcome == AuditOutcome.Succeeded));
        });

    [Fact]
    public Task ReplacementAndSeedPreserveHistoricalBookingAndPriceRowsWithNarrowRuntimeGrants() =>
        fixture.WithDatabaseAsync(async (db, _) =>
        {
            await SeedAsync(db);
            var runtime = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
            var admin = await db.Users.AsNoTracking().SingleAsync(user => user.Username == "admin");
            var customer = await db.Customers.Where(row => row.UserId != null).FirstAsync();
            var start = new DateTime(2026, 12, 2, 6, 0, 0);
            var booking = new Booking
            {
                BookingCode = "AZ-010-SNAPSHOT", CourtId = await db.Courts.Select(row => row.Id).FirstAsync(),
                CustomerId = customer.Id, CreatedByUserId = admin.Id, CreatedAt = start.AddDays(-1),
                StartTime = start, EndTime = start.AddHours(1), OriginalAmount = 80001, FinalAmount = 80001,
                DepositAmount = 25000, DepositPercentSnapshot = 30, DepositDeadlineHoursSnapshot = 2,
                FreeCancelHoursSnapshot = 24, NoShowGraceMinutesSnapshot = 30, BankTransferGraceMinutesSnapshot = 10,
                PriceRevision = 1, BookingType = BookingType.Single, Channel = BookingChannel.Counter,
                Status = BookingStatus.Confirmed, ContactName = "Isolated price snapshot"
            };
            db.Bookings.Add(booking);
            await db.SaveChangesAsync();
            for (var i = 0; i < 2; i++)
                db.BookingPriceDetails.Add(new BookingPriceDetail
                {
                    BookingId = booking.Id, StartTime = start.AddMinutes(i * 30), EndTime = start.AddMinutes((i + 1) * 30),
                    PricePerHour = 80001, Amount = 40000.5m, Revision = 1, IsCurrent = true
                });
            await db.SaveChangesAsync();
            async Task<string> BookingSnapshot() => JsonSerializer.Serialize(new
            {
                Booking = await db.Bookings.AsNoTracking().SingleAsync(row => row.Id == booking.Id),
                Details = await db.BookingPriceDetails.AsNoTracking().OrderBy(row => row.Id).ToArrayAsync(),
                Payments = await db.Payments.CountAsync(), Refunds = await db.RefundRequests.CountAsync(),
                Points = await db.PointTransactions.CountAsync(), Bank = await db.BankTransactions.CountAsync()
            });
            var historicalBooking = await BookingSnapshot();
            var old = await db.PriceRules.OrderBy(row => row.Id).AsNoTracking().ToArrayAsync();
            var service = Service(runtime, admin);
            var loaded = (await service.LoadAsync(DayType.Weekday, default)).Data!;
            Assert.True((await service.ReplaceAsync(DayType.Weekday, loaded.Version, Draft("100000000"), Guid.NewGuid(), default)).IsSuccess);
            var replaced = await SnapshotAsync(db);
            await SeedAsync(db);
            Assert.Equal(replaced, await SnapshotAsync(db));
            Assert.Equal(historicalBooking, await BookingSnapshot());
            var persisted = await db.PriceRules.OrderBy(row => row.Id).AsNoTracking().ToArrayAsync();
            Assert.Equal(old.Length + 1, persisted.Length);
            foreach (var row in old)
            {
                var actual = persisted.Single(price => price.Id == row.Id);
                Assert.Equal((row.DayType, row.StartMinute, row.EndMinute, row.PricePerHour),
                    (actual.DayType, actual.StartMinute, actual.EndMinute, actual.PricePerHour));
                Assert.Equal(row.DayType == DayType.Weekend, actual.IsActive);
            }
            using var output = new StringWriter();
            await new DatabaseVerifier(new PasswordHasher()).VerifyAsync(db, output, fixtures: false);
            Assert.Contains("General integrity checks passed", output.ToString());

            await using var connection = new SqlConnection(runtime);
            await connection.OpenAsync();
            foreach (var sql in new[]
            {
                "UPDATE dbo.PriceRules SET PricePerHour = 1 WHERE 1=0",
                "UPDATE dbo.PriceRules SET StartMinute = 360 WHERE 1=0",
                "UPDATE dbo.PriceRules SET EndMinute = 1440 WHERE 1=0",
                "UPDATE dbo.PriceRules SET DayType = 'Weekday' WHERE 1=0",
                "UPDATE dbo.PriceRules SET Id = 1 WHERE 1=0",
                "DELETE FROM dbo.PriceRules WHERE 1=0",
                "UPDATE dbo.BookingPriceDetails SET Amount = 0 WHERE 1=0",
                "UPDATE dbo.Bookings SET OriginalAmount = 0 WHERE 1=0",
                "UPDATE dbo.Payments SET Amount = 0 WHERE 1=0",
                "UPDATE dbo.RefundRequests SET Amount = 0 WHERE 1=0",
                "UPDATE dbo.PointTransactions SET Points = 0 WHERE 1=0",
                "CREATE TABLE dbo.PriceRulePermissionProbe (Id int)"
            })
            {
                await using var command = new SqlCommand(sql, connection);
                var denied = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
                if (sql.StartsWith("UPDATE dbo.PriceRules SET Id", StringComparison.Ordinal))
                    Assert.Contains(denied.Number, new[] { 229, 230, 8102 });
                else
                    Assert.Contains(denied.Number, new[] { 229, 230, 262 });
            }

            await db.PriceRules.Where(row => row.DayType == DayType.Weekend).ExecuteUpdateAsync(update => update.SetProperty(row => row.IsActive, false));
            var corrupt = await SnapshotAsync(db);
            var seedError = await Assert.ThrowsAsync<InvalidOperationException>(() => SeedAsync(db));
            Assert.Contains("do not have complete active coverage", seedError.Message);
            Assert.Equal(corrupt, await SnapshotAsync(db));
        });

    private static PriceRuleAdministration Service(string connection, User user, IInterceptor? interceptor = null)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connection);
        if (interceptor is not null)
            builder.AddInterceptors(interceptor);
        return new(new ManagementStore(new PooledDbContextFactory<AppDbContext>(builder.Options),
            new TestActor(user), new VietnamClock(TimeProvider.System)));
    }

    private static PriceDraftRow[] Draft(string rate) => [new("Weekday", "360", "1440", rate)];

    private static async Task<string> SnapshotAsync(AppDbContext db) =>
        JsonSerializer.Serialize(await db.PriceRules.AsNoTracking().OrderBy(row => row.Id).ToArrayAsync());

    private static async Task LoginAsync(HttpClient client, string username)
    {
        using var login = await PostAsync(client, "/account/login", await TokenAsync(client),
            [new("Identifier", username), new("Password", FixturePassword)]);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
    }

    private static async Task<bool> WaitForLocksAsync(AppDbContext db, int count)
    {
        var deadline = TimeProvider.System.GetUtcNow().AddSeconds(2);
        do
        {
            var waits = await db.Database.SqlQuery<int>($"""
                SELECT COUNT(*) AS [Value] FROM sys.dm_tran_locks
                WHERE resource_type = 'APPLICATION' AND request_status = 'WAIT' AND resource_database_id = DB_ID()
                """).SingleAsync();
            if (waits >= count) return true;
            await Task.Delay(20);
        } while (TimeProvider.System.GetUtcNow() < deadline);
        return false;
    }

    private sealed class TestActor(User actor) : ICurrentUser
    {
        public CurrentUserIdentity Identity { get; } = new(actor.Id, actor.Username, actor.Role, actor.BranchId, null);
        public string SecurityStamp { get; } = actor.SecurityStamp;
    }

    private sealed class PriceLockObserver : DbCommandInterceptor
    {
        private readonly TaskCompletionSource firstTimeout = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task FirstTimeout => firstTimeout.Task;
        internal List<(DbContextId Context, Guid Transaction)> Attempts { get; } = [];

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("sp_getapplock", StringComparison.Ordinal) &&
                command.Parameters.Cast<DbParameter>().Any(parameter => Equals(parameter.Value, SystemConfigurationLocks.Prices)))
            {
                var context = eventData.Context!;
                Attempts.Add((context.ContextId, context.Database.CurrentTransaction!.TransactionId));
            }
            return ValueTask.FromResult(result);
        }

        public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Exception is SqlException { Number: 51020 })
                firstTimeout.TrySetResult();
            return Task.CompletedTask;
        }
    }

    private sealed class PauseAfterSave(int target) : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int count;
        internal Task Entered => entered.Task;
        internal IsolationLevel? Isolation { get; private set; }
        internal void Release() => released.TrySetResult();

        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref count) == target)
            {
                Isolation = eventData.Context!.Database.CurrentTransaction!.GetDbTransaction().IsolationLevel;
                entered.TrySetResult();
                await released.Task.WaitAsync(cancellationToken);
                throw new DbUpdateException("Isolated price-save test failure.");
            }
            return result;
        }
    }
}

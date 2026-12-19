using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using Xunit.Abstractions;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "SqlServer")]
public sealed partial class ScheduleSqlTests(SqlServerFixture fixture, ITestOutputHelper output)
{
    private const string Contact = "<img src=x onerror=window.injected=true> Khách thử";
    private const string Phone = "0901234567";
    private static readonly DateTime Day = new(2026, 12, 4);

    [Fact]
    public Task ProjectsCommittedDayAndContactFinancialSnapshots() => WithScheduleAsync(async (db, host, seed, _) =>
    {
        using var admin = NewClient(host);
        await SignInAsync(admin, "admin");
        var page = await admin.GetStringAsync("/ops/schedule");
        Assert.Contains("data-branch-select", page);
        Assert.Contains("2026-12-04", page);

        var clean = await SnapshotAsync(db);
        var ledger = (await db.Payments.CountAsync(), await db.RefundRequests.CountAsync(), await db.BookingCodeSequences.CountAsync());
        var url = Url(seed.BranchId);
        using var response = await admin.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var schedule = await JsonAsync(response);
        var record = schedule.RootElement;
        Assert.Equal(seed.BranchId, record.GetProperty("branchId").GetInt32());
        Assert.Equal("2026-12-04", record.GetProperty("date").GetString());
        Assert.Equal("2026-12-04T08:30:00+07:00", record.GetProperty("serverNow").GetString());
        Assert.Equal((360, 1440, 30), (Int(record, "openMinute"), Int(record, "closeMinute"), Int(record, "slotMinutes")));
        Assert.Equal(6, record.GetProperty("courts").GetArrayLength());
        var rows = record.GetProperty("bookings").EnumerateArray().ToArray();
        Assert.Equal(7, rows.Length);
        Assert.Equal(new[] { "CheckedIn", "Completed", "Confirmed", "NoShow", "Pending" },
            rows.Select(x => x.GetProperty("status").GetString()).Distinct().Order());
        var opening = Assert.Single(rows, x => Int(x, "id") == seed.Opening.Id);
        var closing = Assert.Single(rows, x => Int(x, "id") == seed.Closing.Id);
        Assert.Equal((0, 2, "Pending"), (Int(opening, "startSlot"), Int(opening, "spanSlots"), opening.GetProperty("status").GetString()));
        Assert.Equal((32, 4), (Int(closing, "startSlot"), Int(closing, "spanSlots")));
        Assert.Equal(JsonValueKind.Null, closing.GetProperty("phone").ValueKind);
        Assert.Equal(Contact, opening.GetProperty("customer").GetString());
        Assert.Equal(Phone, opening.GetProperty("phone").GetString());
        Assert.Equal(seed.Opening.RowVersion, opening.GetProperty("version").GetBytesFromBase64());
        Assert.Equal(new[] { "code", "courtId", "customer", "deposit", "final", "id", "paid", "phone", "reservedRefund",
            "spanSlots", "startSlot", "status", "version" }, opening.EnumerateObject().Select(x => x.Name).Order(StringComparer.Ordinal));

        using var detail = await admin.GetAsync($"/ops/bookings/{seed.Opening.Id}/panel");
        Assert.True(detail.Headers.CacheControl?.NoStore);
        using var panel = await JsonAsync(detail);
        var fields = panel.RootElement;
        Assert.Equal(100000m, Money(fields, "original"));
        Assert.Equal(10m, Money(fields, "discount"));
        Assert.Equal(90000m, Money(fields, "final"));
        Assert.Equal(30000m, Money(fields, "deposit"));
        Assert.Equal(35000m, Money(fields, "paid"));
        Assert.Equal(10000m, Money(fields, "reservedRefund"));
        Assert.Equal("Online", fields.GetProperty("channel").GetString());
        Assert.Equal(Contact, fields.GetProperty("customer").GetString());
        Assert.Equal("2026-12-04T05:00:00", fields.GetProperty("depositDeadline").GetString());

        var customer = await db.Customers.SingleAsync(x => x.Id == seed.Opening.CustomerId);
        customer.FullName = "Tên hồ sơ đã đổi";
        customer.PhoneNumber = "0999999999";
        await db.SaveChangesAsync();
        using var afterProfile = await admin.GetAsync(url);
        using var content = await JsonAsync(afterProfile);
        Assert.Equal(Contact, content.RootElement.GetProperty("bookings")[0].GetProperty("customer").GetString());
        Assert.Equal(Phone, content.RootElement.GetProperty("bookings")[0].GetProperty("phone").GetString());
        using var nextDay = await admin.GetAsync(Url(seed.BranchId, "2026-12-05"));
        using var next = await JsonAsync(nextDay);
        Assert.DoesNotContain(next.RootElement.GetProperty("bookings").EnumerateArray(), x => Int(x, "id") == seed.Closing.Id);
        using var empty = await admin.GetAsync(Url(seed.EmptyBranchId));
        using var emptyDay = await JsonAsync(empty);
        Assert.Equal(0, emptyDay.RootElement.GetProperty("courts").GetArrayLength());
        Assert.Equal(0, emptyDay.RootElement.GetProperty("bookings").GetArrayLength());
        Assert.Equal(clean, await SnapshotAsync(db));
        Assert.Equal(ledger, (await db.Payments.CountAsync(), await db.RefundRequests.CountAsync(), await db.BookingCodeSequences.CountAsync()));

        await VerifyBrowserWhenRequestedAsync(db, seed, host);
    });

    [Fact]
    public Task EnforcesScheduleRolesBranchIdorAndNoStoreWithBoundaryAudit() => WithScheduleAsync(async (db, host, seed, _) =>
    {
        using var guest = NewClient(host);
        using var admin = NewClient(host);
        using var manager = NewClient(host);
        using var staff = NewClient(host);
        using var customer = NewClient(host);
        await SignInAsync(admin, "admin");
        await SignInAsync(manager, "manager1");
        await SignInAsync(staff, "staff1_1");
        await SignInAsync(customer, "customer1");

        await AssertErrorAsync(guest, Url(seed.BranchId), HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
        await AssertErrorAsync(guest, $"/ops/bookings/{seed.Opening.Id}/panel", HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
        await AssertErrorAsync(customer, Url(seed.BranchId), HttpStatusCode.Forbidden, "BKG_FORBIDDEN");
        await AssertErrorAsync(customer, $"/ops/bookings/{seed.Opening.Id}/panel", HttpStatusCode.Forbidden, "BKG_FORBIDDEN");
        using var deniedPage = await customer.GetAsync("/ops/schedule");
        Assert.Equal("/error/403", RedirectPath(deniedPage));
        using var guestPage = await guest.GetAsync("/ops/schedule");
        Assert.StartsWith("/account/login", RedirectPath(guestPage));
        using var foreign = await admin.GetAsync(Url(seed.ForeignBranchId));
        Assert.Equal(HttpStatusCode.OK, foreign.StatusCode);
        await AssertErrorAsync(admin, Url(int.MaxValue), HttpStatusCode.NotFound, "SCHEDULE_NOT_FOUND");
        await AssertErrorAsync(admin, Url(seed.BranchId, "2026-02-30"), HttpStatusCode.UnprocessableEntity, "VAL_FORMAT");
        await AssertErrorAsync(admin, Url(seed.BranchId, "04/12/2026"), HttpStatusCode.UnprocessableEntity, "VAL_FORMAT");

        foreach (var operatorClient in new[] { manager, staff })
        {
            var html = await operatorClient.GetStringAsync("/ops/schedule");
            Assert.DoesNotContain("data-branch-select", html);
            using var own = await operatorClient.GetAsync(Url(seed.BranchId));
            Assert.Equal(HttpStatusCode.OK, own.StatusCode);
            var other = await AssertErrorAsync(operatorClient, Url(seed.ForeignBranchId), HttpStatusCode.Forbidden, "BKG_FORBIDDEN");
            var missing = await AssertErrorAsync(operatorClient, Url(int.MaxValue), HttpStatusCode.Forbidden, "BKG_FORBIDDEN");
            Assert.Equal(other, missing);
            await AssertErrorAsync(operatorClient, $"/ops/bookings/{seed.ForeignBooking.Id}/panel",
                HttpStatusCode.Forbidden, "BKG_FORBIDDEN");
            await AssertErrorAsync(operatorClient, $"/ops/bookings/{int.MaxValue}/panel",
                HttpStatusCode.NotFound, "SCHEDULE_NOT_FOUND");
        }

        var actor = await db.Users.SingleAsync(x => x.Username == "staff1_1");
        await db.Entry(actor).ReloadAsync();
        actor.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();
        await AssertErrorAsync(staff, Url(seed.BranchId), HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
        await SignInAsync(staff, "staff1_1");
        await db.Entry(actor).ReloadAsync();
        actor.BranchId = seed.ForeignBranchId;
        await db.SaveChangesAsync();
        await AssertErrorAsync(staff, $"/ops/bookings/{seed.Opening.Id}/panel", HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
        await SignInAsync(staff, "staff1_1");
        await AssertErrorAsync(staff, $"/ops/bookings/{seed.Opening.Id}/panel", HttpStatusCode.Forbidden, "BKG_FORBIDDEN");
        using var newlyOwn = await staff.GetAsync($"/ops/bookings/{seed.ForeignBooking.Id}/panel");
        Assert.Equal(HttpStatusCode.OK, newlyOwn.StatusCode);
        await db.Entry(actor).ReloadAsync();
        actor.IsActive = false;
        await db.SaveChangesAsync();
        await AssertErrorAsync(staff, $"/ops/bookings/{seed.ForeignBooking.Id}/panel", HttpStatusCode.Unauthorized, "AUTH_REQUIRED");

        var managerActor = await db.Users.SingleAsync(x => x.Username == "manager1");
        await db.Entry(managerActor).ReloadAsync();
        managerActor.Role = Role.Staff;
        await db.SaveChangesAsync();
        await AssertErrorAsync(manager, $"/ops/bookings/{seed.Opening.Id}/panel", HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
        await SignInAsync(manager, "manager1");
        ((ScheduleClock)host.Services.GetRequiredService<TimeProvider>()).Advance(TimeSpan.FromHours(3));
        await AssertErrorAsync(manager, $"/ops/bookings/{seed.Opening.Id}/panel", HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
        Assert.True(await db.AuditLogs.AnyAsync(x => x.Action == "Schedule.Read" && x.Outcome == AuditOutcome.Denied));
        Assert.True(await db.AuditLogs.AnyAsync(x => x.Action == "Schedule.Panel" && x.Outcome == AuditOutcome.Denied));
        Assert.False(await db.AuditLogs.AnyAsync(x => x.EntityType == "Schedule" && x.Outcome == AuditOutcome.Succeeded));
        Assert.False(await db.AuditLogs.Where(x => x.EntityType == "Schedule").GroupBy(x => x.CorrelationId).AnyAsync(g => g.Count() > 1));
    });

    [Fact]
    public Task FailsClosedOnOverlappingAndMalformedStoredIntervals() => WithScheduleAsync(async (db, host, seed, _) =>
    {
        using var client = NewClient(host);
        await SignInAsync(client, "admin");
        var overlap = NewBooking(seed.Opening.CourtId, seed.Opening.CustomerId, seed.Opening.CreatedByUserId!.Value,
            Day.AddHours(6.5), Day.AddHours(7.5), BookingStatus.Pending);
        db.Bookings.Add(overlap);
        await db.SaveChangesAsync();
        await AssertErrorAsync(client, Url(seed.BranchId), HttpStatusCode.Conflict, "BKG_INVALID_STATE");

        overlap.Status = BookingStatus.Cancelled;
        overlap.CancelledAt = Day.AddHours(8);
        overlap.CancelReason = "Fixture";
        await db.SaveChangesAsync();
        using var healthy = await client.GetAsync(Url(seed.BranchId));
        Assert.Equal(HttpStatusCode.OK, healthy.StatusCode);

        await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.Bookings NOCHECK CONSTRAINT CK_Bookings_Slot;");
        seed.Closing.StartTime = seed.Closing.StartTime.AddMinutes(1);
        await db.SaveChangesAsync();
        await AssertErrorAsync(client, Url(seed.BranchId), HttpStatusCode.Conflict, "BKG_INVALID_STATE");
        await AssertErrorAsync(client, $"/ops/bookings/{seed.Closing.Id}/panel", HttpStatusCode.Conflict, "BKG_INVALID_STATE");
    });

    [Fact]
    public Task ScheduleReadWaitsForCommittedBookingAndDoesNotChangeState() => WithScheduleAsync(async (db, host, seed, probe) =>
    {
        using var client = NewClient(host);
        await SignInAsync(client, "admin");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = timeout.Token;
        await using var pending = await db.Database.BeginTransactionAsync(ct);
        var added = NewBooking(seed.Closing.CourtId, seed.Closing.CustomerId, seed.Closing.CreatedByUserId!.Value,
            Day.AddHours(18), Day.AddHours(19), BookingStatus.Confirmed);
        db.Bookings.Add(added);
        await db.SaveChangesAsync(ct);
        var observed = probe.ObserveBookings();
        var fetching = client.GetAsync(Url(seed.BranchId), ct);
        try
        {
            var session = await observed.WaitAsync(ct);
            await using var maintenance = new SqlConnection(db.Database.GetConnectionString());
            await maintenance.OpenAsync(ct);
            await using var wait = maintenance.CreateCommand();
            wait.CommandText = "SELECT blocking_session_id FROM sys.dm_exec_requests WHERE session_id = @session AND wait_type LIKE 'LCK%'";
            wait.Parameters.AddWithValue("@session", session);
            while (Convert.ToInt32(await wait.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) <= 0)
                await Task.Delay(20, ct);
            Assert.False(fetching.IsCompleted);
            await pending.CommitAsync(ct);
            using var response = await fetching;
            using var content = await JsonAsync(response);
            Assert.Contains(content.RootElement.GetProperty("bookings").EnumerateArray(), x => Int(x, "id") == added.Id);
        }
        finally
        {
            if (!fetching.IsCompleted)
                await timeout.CancelAsync();
        }
        Assert.Equal(BookingStatus.Confirmed, await db.Bookings.Where(x => x.Id == added.Id).Select(x => x.Status).SingleAsync());
    });

    [Fact]
    public Task MeasuresAuthenticatedScheduleCommandsAndLatencyWithRepresentativeRows() =>
        WithScheduleAsync(async (db, host, seed, probe) =>
        {
            using var client = NewClient(host);
            await SignInAsync(client, "manager1");
            var url = Url(seed.BranchId);
            for (var i = 0; i < 5; i++)
            {
                using var warmup = await client.GetAsync(url);
                warmup.EnsureSuccessStatusCode();
            }
            probe.Reset();
            using (var empty = await client.GetAsync(Url(seed.BranchId, "2026-12-20")))
                empty.EnsureSuccessStatusCode();
            var emptyCommands = probe.Commands;
            var elapsed = new List<double>();
            var queryCounts = new HashSet<int>();
            var bytes = 0;
            for (var i = 0; i < 35; i++)
            {
                probe.Reset();
                var timer = Stopwatch.StartNew();
                using var response = await client.GetAsync(url);
                response.EnsureSuccessStatusCode();
                bytes = (await response.Content.ReadAsByteArrayAsync()).Length;
                elapsed.Add(timer.Elapsed.TotalMilliseconds);
                queryCounts.Add(probe.Commands);
            }
            Assert.InRange(emptyCommands, 1, 10);
            Assert.Equal(emptyCommands, Assert.Single(queryCounts));
            elapsed.Sort();
            double Percentile(double p) => elapsed[(int)Math.Ceiling(elapsed.Count * p) - 1];
            var rowCount = await db.Bookings.CountAsync();
            var extra = Enumerable.Range(1, 8).Select(i => new Court
            {
                Name = $"Fixture mở rộng {i}", BranchId = seed.BranchId, IsActive = true, CourtType = CourtType.Standard
            }).ToArray();
            db.Courts.AddRange(extra);
            await db.SaveChangesAsync();
            db.Bookings.AddRange(from court in extra
                from hour in new[] { 7, 10, 13, 16 }
                select NewBooking(court.Id, seed.Opening.CustomerId, seed.Opening.CreatedByUserId!.Value,
                    Day.AddHours(hour), Day.AddHours(hour + 1), BookingStatus.Confirmed));
            await db.SaveChangesAsync();
            probe.Reset();
            using var larger = await client.GetAsync(url);
            larger.EnsureSuccessStatusCode();
            using var dense = await JsonAsync(larger);
            Assert.Equal(14, dense.RootElement.GetProperty("courts").GetArrayLength());
            Assert.Equal(39, dense.RootElement.GetProperty("bookings").GetArrayLength());
            Assert.Equal(emptyCommands, probe.Commands);
            output.WriteLine(string.Join("; ",
                $"mvc=TestServer authenticated; warmups=5; sequential={elapsed.Count}",
                $"fixtureRows={rowCount}; courts=6; targetRows=7; sqlCommands={emptyCommands}; bytes={bytes}",
                FormattableString.Invariant($"p50Ms={Percentile(.5):F2}; p95Ms={Percentile(.95):F2}; maxMs={elapsed[^1]:F2}")));
            output.WriteLine($"denseCourts=14; denseVisibleBookings=39; sqlCommands={probe.Commands}");
        });

    private Task WithScheduleAsync(Func<AppDbContext, Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>,
        ScheduleSeed, CommandProbe, Task> test, TimeProvider? clock = null,
        Action<Microsoft.AspNetCore.Hosting.IWebHostBuilder>? configure = null, params IInterceptor[] interceptors) =>
        fixture.WithDatabaseAsync(async (db, _) =>
    {
        await SeedAsync(db);
        var seed = await AddScheduleAsync(db);
        var runtime = await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true);
        var counter = new CommandProbe();
        using var root = new AeroZoneWebApplicationFactory();
        using var host = Configure(root, runtime, clock ?? new ScheduleClock(), builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDbContextFactory<AppDbContext>>();
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.AddDbContextFactory<AppDbContext>(options => options.UseSqlServer(runtime)
                    .AddInterceptors(counter, counter.ReadGate).AddInterceptors(interceptors));
            });
            configure?.Invoke(builder);
        });
        await test(db, host, seed, counter);
    });

    private static async Task SignInAsync(HttpClient client, string user)
    {
        using var response = await PostAsync(client, "/account/login", await TokenAsync(client),
            [new("Identifier", user), new("Password", FixturePassword)]);
        Assert.Equal(user.StartsWith("customer", StringComparison.Ordinal) ? "/portal/search" : "/ops/schedule", RedirectPath(response));
    }

    private static string Url(int branch, string date = "2026-12-04") => $"/api/schedule?branchId={branch}&date={date}";
    private static int Int(JsonElement json, string property) => json.GetProperty(property).GetInt32();
    private static decimal Money(JsonElement json, string property) => json.GetProperty(property).GetDecimal();
    private static async Task<JsonDocument> JsonAsync(HttpResponseMessage message) =>
        JsonDocument.Parse(await message.Content.ReadAsByteArrayAsync());

    private static async Task<string?> AssertErrorAsync(HttpClient client, string path, HttpStatusCode status, string code)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = await JsonAsync(response);
        Assert.Equal((int)status, Int(json.RootElement, "status"));
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
        Assert.True(Guid.TryParseExact(json.RootElement.GetProperty("traceId").GetString(), "N", out _));
        Assert.DoesNotContain(Contact, json.RootElement.GetRawText());
        Assert.DoesNotContain(Phone, json.RootElement.GetRawText());
        return json.RootElement.GetProperty("detail").GetString();
    }

    private static async Task<string[]> SnapshotAsync(AppDbContext db)
    {
        var versions = await db.Bookings.AsNoTracking().OrderBy(x => x.Id).Select(x => x.RowVersion).ToArrayAsync();
        return versions.Select(Convert.ToBase64String).ToArray();
    }

    private sealed class CommandProbe : DbCommandInterceptor
    {
        private int commands;
        private int synchronousCommands;
        private long commandTicks;
        private TaskCompletionSource<int>? observer;
        private TaskCompletionSource<int>? bankLockObserver;
        internal ReaderCommitGate ReadGate { get; } = new();
        internal int Commands => Volatile.Read(ref commands);
        internal int SynchronousCommands => Volatile.Read(ref synchronousCommands);
        internal double CommandMilliseconds => TimeSpan.FromTicks(Interlocked.Read(ref commandTicks)).TotalMilliseconds;
        internal void Reset()
        {
            Interlocked.Exchange(ref commands, 0);
            Interlocked.Exchange(ref synchronousCommands, 0);
            Interlocked.Exchange(ref commandTicks, 0);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result) => CountSynchronous(result);

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result) => CountSynchronous(result);

        public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<object> result) => CountSynchronous(result);

        public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result) => TimeSynchronous(eventData, result);

        public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData,
            int result) => TimeSynchronous(eventData, result);

        public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData,
            object? result) => TimeSynchronous(eventData, result);

        private InterceptionResult<T> CountSynchronous<T>(InterceptionResult<T> result)
        {
            Interlocked.Increment(ref commands);
            Interlocked.Increment(ref synchronousCommands);
            return result;
        }

        private T TimeSynchronous<T>(CommandExecutedEventData eventData, T result)
        {
            Interlocked.Add(ref commandTicks, eventData.Duration.Ticks);
            return result;
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            Interlocked.Add(ref commandTicks, eventData.Duration.Ticks);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            Interlocked.Add(ref commandTicks, eventData.Duration.Ticks);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            object? result, CancellationToken cancellationToken = default)
        {
            Interlocked.Add(ref commandTicks, eventData.Duration.Ticks);
            return ValueTask.FromResult(result);
        }

        internal Task<int> ObserveReceivingAccountLock()
        {
            bankLockObserver = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return bankLockObserver.Task;
        }

        internal Task<int> ObserveBookings()
        {
            observer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return observer.Task;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref commands);
            if (command.Connection is SqlConnection connection && command.CommandText.Contains("FROM [Bookings]", StringComparison.Ordinal))
                observer?.TrySetResult(connection.ServerProcessId);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref commands);
            if (bankLockObserver is not null && command.Connection is SqlConnection sql &&
                command.Parameters.Cast<DbParameter>().Any(p => Equals(p.Value, "AeroZone:Configuration:ReceivingAccounts")))
                bankLockObserver.TrySetResult(sql.ServerProcessId);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref commands);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class ScheduleClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 4, 1, 30, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        internal void Advance(TimeSpan delta) => now += delta;
    }
}

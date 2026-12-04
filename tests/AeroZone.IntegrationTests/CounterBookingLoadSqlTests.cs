using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    [Fact]
    public Task CounterFixedRateHttpCreatesPreserveSqlIntegrity() => fixture.WithDatabaseAsync(async (db, _) =>
    {
        const int actorCount = 20;
        const int arrivalsPerSecond = 50;
        const int seconds = 4;
        const int count = arrivalsPerSecond * seconds;
        const int dates = 5;
        const int pool = 64;
        await SeedAsync(db);
        var branch = await db.Branches.OrderBy(x => x.Id).FirstAsync();
        var tier = await db.MembershipTiers.OrderBy(x => x.MinPoints).FirstAsync();
        var sample = await db.Users.FirstAsync(x => x.Role == Role.Staff);
        var actors = Enumerable.Range(0, actorCount).Select(i => new User
        {
            BranchId = branch.Id, Username = $"counterload{i:D2}", FullName = "Counter load fixture",
            PasswordHash = sample.PasswordHash, Role = Role.Staff, IsActive = true,
            CreatedAt = Day, SecurityStamp = Guid.NewGuid().ToString("N")
        }).ToArray();
        var courts = Enumerable.Range(0, count / dates).Select(i => new Court
        {
            BranchId = branch.Id, Name = $"Load court {i:D2}", CourtType = CourtType.Standard, IsActive = true
        }).ToArray();
        var customers = Enumerable.Range(0, count).Select(i => new Customer
        {
            OriginBranchId = branch.Id, FullName = $"Counter load customer {i:D3}", PhoneNumber = $"0971234{i:D3}",
            MembershipTierId = tier.Id, IsActive = true, CreatedAt = Day
        }).ToArray();
        db.AddRange(actors);
        db.AddRange(courts);
        db.AddRange(customers);
        await db.SaveChangesAsync();
        var emptyCalendar = Environment.GetEnvironmentVariable("AEROZONE_LOAD_EMPTY_CALENDAR") == "1";
        var loadedDates = emptyCalendar ? Enumerable.Empty<int>() : Enumerable.Range(6, dates);
        var existing = (from day in loadedDates
                        from item in courts.Select((court, index) => (court, index))
                        select new Booking
                        {
                            BookingCode = $"BK{Day.AddDays(day):yyyyMMdd}-{item.index + 1:D3}",
                            CourtId = item.court.Id, CustomerId = customers[(item.index * dates) + day - 6].Id,
                            CreatedByUserId = actors[0].Id, CreatedAt = Day,
                            StartTime = Day.AddDays(day).AddHours(16), EndTime = Day.AddDays(day).AddHours(17),
                            Status = BookingStatus.Confirmed, Channel = BookingChannel.Counter, BookingType = BookingType.Single,
                            ContactName = "Existing booking fixture", PriceRevision = 1, DepositDeadlineHoursSnapshot = 2,
                            FreeCancelHoursSnapshot = 24, NoShowGraceMinutesSnapshot = 15, BankTransferGraceMinutesSnapshot = 15
                        }).ToArray();
        db.Bookings.AddRange(existing);
        db.BookingCodeSequences.AddRange(loadedDates.Select(day =>
            new BookingCodeSequence { BookingDate = DateOnly.FromDateTime(Day.AddDays(day)), LastSequence = courts.Length }));
        await db.SaveChangesAsync();
        db.BookingPriceDetails.AddRange(existing.SelectMany(booking => Enumerable.Range(0, 2).Select(block =>
            new BookingPriceDetail { BookingId = booking.Id, Revision = 1, IsCurrent = true,
                StartTime = booking.StartTime.AddMinutes(30 * block), EndTime = booking.StartTime.AddMinutes(30 * (block + 1)) })));
        await db.SaveChangesAsync();
        var existingIds = existing.Select(x => x.Id).ToHashSet();
        var initialLedger = await Ledger();

        var runtime = new SqlConnectionStringBuilder(await fixture.CreateRuntimeConnectionAsync(db, authenticationWrites: true))
        {
            Pooling = true, MaxPoolSize = pool
        }.ConnectionString;
        var clock = new ScheduleClock();
        var attempts = new LoadReceiptAttempts();
        using var root = new AeroZoneWebApplicationFactory();
        using var host = Configure(root, runtime, clock, builder => builder.ConfigureLogging(logging => logging.AddProvider(attempts))
            .ConfigureServices(services =>
        {
            services.RemoveAll<IDbContextFactory<AppDbContext>>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.AddDbContextFactory<AppDbContext>(options => options.UseSqlServer(runtime)
                .AddInterceptors(attempts, new LoadConnectionFailures(attempts)));
        }));
        host.Server.PreserveExecutionContext = true;
        var cookieOptions = host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var clients = new List<(HttpClient Client, string Token)>();
        try
        {
            foreach (var actor in actors)
            {
                var client = NewClient(host);
                // Mint fixture tickets before timing. The real cookie middleware validates each
                // principal in SQL, and the application supplies the antiforgery token over HTTP.
                var scheme = CookieAuthenticationDefaults.AuthenticationScheme;
                var identity = new ClaimsIdentity(
                    [new(ClaimTypes.NameIdentifier, actor.Id.ToString(CultureInfo.InvariantCulture)),
                     new(ClaimTypes.Name, actor.Username), new(ClaimTypes.Role, actor.Role.ToString()),
                     new("branch", branch.Id.ToString(CultureInfo.InvariantCulture)),
                     new("stamp", actor.SecurityStamp), new("password-change-required", "0"),
                     new("aerozone:session", Guid.NewGuid().ToString("N"))], scheme);
                var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity),
                    new AuthenticationProperties { IssuedUtc = clock.GetUtcNow(), ExpiresUtc = clock.GetUtcNow().AddHours(1) }, scheme);
                client.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", $"{cookieOptions.Cookie.Name}={cookieOptions.TicketDataFormat.Protect(ticket)}");
                var token = await TokenAsync(client, FormPath(branch.Id, courts[0].Id, 4));
                clients.Add((client, token));
            }

            for (var i = 0; i < 10; i++)
            {
                var warm = await Create(i, 20 + i % dates, Stopwatch.StartNew());
                Assert.Equal(201, warm.Status);
            }

            var stopwatch = Stopwatch.StartNew();
            var work = new Task<LoadResult>[count];
            for (var i = 0; i < count; i++)
            {
                var due = TimeSpan.FromSeconds((double)i / arrivalsPerSecond);
                var delay = due - stopwatch.Elapsed;
                if (delay > TimeSpan.Zero) await Task.Delay(delay);
                work[i] = Create(i, 6 + i % dates, stopwatch);
            }
            var results = await Task.WhenAll(work);
            var totalTime = stopwatch.Elapsed.TotalSeconds;
            var created = results.Where(x => x.Status == 201).ToArray();
            var retries = results.GroupBy(x => attempts.Retries(x.Resource)).OrderBy(g => g.Key);
            var rejected = results.Where(x => x.Status != 201).GroupBy(x => (x.Status, x.Code));
            var gaps = results.Select((x, i) => x.Arrival - i * 1000d / arrivalsPerSecond).ToArray();
            output.WriteLine(FormattableString.Invariant(
                $"HTTP Counter TestServer; warmups=10; offeredRate={arrivalsPerSecond}; duration={seconds}s; offered={count}; admitted={results.Count(x => attempts.Count(x.Resource) > 0)}; successes={created.Length}; rejected={results.Length - created.Length}; throughput={created.Length / totalTime:F2}/s; maxArrivalLagMs={gaps.Max():F2}; actors={actorCount}; courtCount={courts.Length}; dates={dates}; existing={existing.Length}; poolMax={pool}; hostCpus={Environment.ProcessorCount}; sqlImage=SQLServer2022Developer"));
            output.WriteLine($"overall {Summary(results)}; success {Summary(created)}; rejected=[{string.Join(',', rejected.Select(g => $"{g.Key.Status}/{g.Key.Code}={g.Count()}"))}]; retries=[{string.Join(',', retries.Select(g => $"{g.Key}={g.Count()}"))}]; SQLCommandErrors=[{attempts.Errors()}]");

            var rows = await db.Bookings.AsNoTracking().ToArrayAsync();
            var receipts = await db.AuditLogs.AsNoTracking().Where(x => x.Operation == "CreateBooking").ToArrayAsync();
            var sequence = await db.BookingCodeSequences.AsNoTracking().ToArrayAsync();
            var prices = await db.BookingPriceDetails.AsNoTracking().ToArrayAsync();
            Assert.Empty(rows.GroupBy(x => x.CourtId).SelectMany(g => g.SelectMany(a =>
                g.Where(b => a.Id < b.Id && a.StartTime < b.EndTime && b.StartTime < a.EndTime))));
            Assert.Equal(existing.Length + created.Length + 10, rows.Length);
            Assert.Equal(rows.Length, rows.Select(x => x.BookingCode).Distinct().Count());
            Assert.Equal(rows.Count(x => !existingIds.Contains(x.Id)), receipts.Length);
            Assert.Equal(receipts.Length, receipts.Select(x => x.EntityId).Distinct().Count());
            Assert.All(receipts, row => Assert.Equal(AuditOutcome.Succeeded, row.Outcome));
            Assert.Equal(rows.Length, sequence.Sum(x => x.LastSequence));
            Assert.All(sequence, day => Assert.Equal(rows.Count(x => DateOnly.FromDateTime(x.StartTime) == day.BookingDate), day.LastSequence));
            Assert.Equal(rows.Length * 2, prices.Length);
            Assert.All(prices.GroupBy(x => x.BookingId), group => Assert.Equal(2, group.Count(x => x.Revision == 1 && x.IsCurrent)));
            Assert.Equal(initialLedger, await Ledger());
            Assert.Equal(count, created.Length);
            output.WriteLine($"integrity: bookings={rows.Length}; receipts={receipts.Length}; sequences={sequence.Sum(x => x.LastSequence)}; blocks={prices.Length}; overlaps=0; ledgerUnchanged=true");
        }
        finally
        {
            foreach (var client in clients) client.Client.Dispose();
            using var connection = new SqlConnection(runtime);
            SqlConnection.ClearPool(connection);
        }

        async Task<LoadResult> Create(int index, int day, Stopwatch watch)
        {
            var (client, token) = clients[index % actorCount];
            var key = Guid.NewGuid().ToString("N");
            var resource = BookingReceipts.ReceiptScope.Create(actors[index % actorCount].Id, key, "").Resource;
            var arrival = watch.Elapsed.TotalMilliseconds;
            var date = Day.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var fields = SlotFields(courts[index / dates].Id, customers[index].Id, "08:00", "09:00")
                .Select(pair => pair.Key == "date" ? new("date", date) : pair);
            attempts.Request.Value = resource;
            try
            {
                using var response = await PostAsync(client, CreatePath, token,
                    fields.Concat(new KeyValuePair<string, string>[] { new("name", "Counter load"), new("requestKey", key) }));
                var type = response.Content.Headers.ContentType?.MediaType;
                var code = "non-json";
                if (type is "application/json" or "application/problem+json")
                {
                    using var body = await JsonAsync(response);
                    code = body.RootElement.TryGetProperty("code", out var value) ? value.GetString() : null;
                }
                return new((int)response.StatusCode, code, resource, arrival, watch.Elapsed.TotalMilliseconds - arrival);
            }
            finally { attempts.Request.Value = null; }
        }

        async Task<(int, int, int, int)> Ledger() => (await db.Payments.CountAsync(), await db.RefundRequests.CountAsync(),
            await db.BankTransactions.CountAsync(), await db.PointTransactions.CountAsync());
    });

    private static string Summary(LoadResult[] results)
    {
        if (results.Length == 0) return "n/a";
        var sorted = results.Select(x => x.Elapsed).Order().ToArray();
        var p50 = sorted[(int)Math.Ceiling(sorted.Length * .5) - 1];
        var p95 = sorted[(int)Math.Ceiling(sorted.Length * .95) - 1];
        return FormattableString.Invariant($"p50={p50:F2}ms p95={p95:F2}ms max={sorted[^1]:F2}ms");
    }

    private sealed record LoadResult(int Status, string? Code, string Resource, double Arrival, double Elapsed);

    private sealed class LoadReceiptAttempts : DbCommandInterceptor, ILoggerProvider
    {
        private readonly ConcurrentDictionary<string, int> calls = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, int> errors = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, int> retries = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, int> connections = new(StringComparer.Ordinal);
        internal AsyncLocal<string?> Request { get; } = new();
        public int Count(string resource) => calls.GetValueOrDefault(resource);
        public int Retries(string resource) => retries.GetValueOrDefault(resource);
        public string Errors() => string.Join(',', errors.Concat(connections).OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}"));
        public ILogger CreateLogger(string categoryName) => new RetryLogger(this, categoryName.EndsWith(".SqlBookingService", StringComparison.Ordinal));
        public void Dispose() { }

        private sealed class RetryLogger(LoadReceiptAttempts probe, bool observesBooking) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => observesBooking && logLevel == LogLevel.Warning;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel) && probe.Request.Value is { } resource &&
                    formatter(state, exception).StartsWith("Retrying booking creation", StringComparison.Ordinal))
                    probe.retries.AddOrUpdate(resource, 1, (_, count) => count + 1);
            }
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("sp_getapplock", StringComparison.Ordinal))
                foreach (DbParameter parameter in command.Parameters)
                    if (parameter.Value is string resource && resource.StartsWith("AeroZone:Receipt:", StringComparison.Ordinal))
                        calls.AddOrUpdate(resource, 1, (_, count) => count + 1);
            return ValueTask.FromResult(result);
        }

        public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData,
            CancellationToken cancellationToken = default)
        {
            var number = eventData.Exception is SqlException sql ? sql.Number.ToString(CultureInfo.InvariantCulture) : eventData.Exception.GetType().Name;
            var stage = command.CommandText.Contains("sp_getapplock", StringComparison.Ordinal) ? "appLock" :
                command.CommandText.Contains("BookingCodeSequences", StringComparison.Ordinal) ? "sequence" :
                command.CommandText.Contains("Bookings", StringComparison.Ordinal) ? "booking" : "other";
            errors.AddOrUpdate($"{number}/{stage}", 1, (_, count) => count + 1);
            return Task.CompletedTask;
        }

        internal void RecordConnectionFailure(Exception error)
        {
            var number = error is SqlException sql ? sql.Number.ToString(CultureInfo.InvariantCulture) : error.GetType().Name;
            connections.AddOrUpdate($"{number}/connection", 1, (_, count) => count + 1);
        }
    }

    private sealed class LoadConnectionFailures(LoadReceiptAttempts probe) : DbConnectionInterceptor
    {
        public override Task ConnectionFailedAsync(DbConnection connection, ConnectionErrorEventData eventData,
            CancellationToken cancellationToken = default)
        {
            probe.RecordConnectionFailure(eventData.Exception);
            return Task.CompletedTask;
        }
    }
}

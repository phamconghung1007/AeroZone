using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    private const string WednesdayDate = "2026-12-09";
    private const string PreviewPath = "/api/pricing/preview";
    private const string CreatePath = "/ops/bookings";

    [Fact]
    public Task CounterFormEnforcesScopeCsrfAndIndependentRateLimits() => WithScheduleAsync(async (db, host, seed, _) =>
    {
        using var admin = NewClient(host);
        using var staff = NewClient(host);
        using var manager = NewClient(host);
        using var guest = NewClient(host);
        using var customer = NewClient(host);
        var form = FormPath(seed.BranchId, seed.Opening.CourtId, 21);
        await AssertErrorAsync(guest, form, HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
        await SignInAsync(admin, "admin");
        await SignInAsync(staff, "staff1_1");
        await SignInAsync(manager, "manager1");
        await SignInAsync(customer, "customer1");
        await AssertErrorAsync(customer, form, HttpStatusCode.Forbidden, "BKG_FORBIDDEN");
        await AssertErrorAsync(staff, FormPath(seed.ForeignBranchId, seed.ForeignBooking.CourtId, 21),
            HttpStatusCode.Forbidden, "BKG_FORBIDDEN");
        await AssertErrorAsync(staff, FormPath(seed.BranchId, seed.ForeignBooking.CourtId, 21),
            HttpStatusCode.Forbidden, "BKG_FORBIDDEN");
        await AssertErrorAsync(admin, FormPath(seed.BranchId, int.MaxValue, 21),
            HttpStatusCode.NotFound, "BKG_COURT_NOT_FOUND");
        await AssertErrorAsync(admin, FormPath(seed.BranchId, seed.Opening.CourtId, 36),
            HttpStatusCode.UnprocessableEntity, "VAL_FORMAT");
        Assert.Contains("data-counter-form", await admin.GetStringAsync(form));
        Assert.Contains("value=\"24:00\"", await manager.GetStringAsync(FormPath(seed.BranchId, seed.Opening.CourtId, 34)));
        var token = await TokenAsync(staff, form);
        var fields = SlotFields(seed.Opening.CourtId, seed.Opening.CustomerId);
        foreach (var path in new[] { PreviewPath, CreatePath, "/api/customers/exact-phone", "/api/customers/quick-add" })
        {
            using var missing = await staff.PostAsync(path, new FormUrlEncodedContent(fields));
            await AssertBookingProblem(missing, 422, "VAL_CSRF");
            using var invalid = await PostAsync(staff, path, "invalid", fields);
            await AssertBookingProblem(invalid, 422, "VAL_CSRF");
        }
        using (var tampered = await PostAsync(staff, PreviewPath, token, fields.Append(new("finalAmount", "1"))))
            await AssertBookingProblem(tampered, 422, "VAL_FORMAT");
        for (var i = 0; i < 28; i++)
        {
            using var invalid = await PostAsync(staff, CreatePath, token, fields);
            await AssertBookingProblem(invalid, 422, "VAL_FORMAT");
        }
        using (var limited = await PostAsync(staff, CreatePath, token, fields))
        {
            await AssertBookingProblem(limited, 429, "BKG_RATE_LIMIT");
            Assert.NotNull(limited.Headers.RetryAfter);
        }
        using (var allowed = await PostAsync(manager, PreviewPath, await TokenAsync(manager, form), fields))
            allowed.EnsureSuccessStatusCode();
        using (var independent = await PostAsync(manager, CreatePath, await TokenAsync(manager, form), fields))
            await AssertBookingProblem(independent, 422, "VAL_FORMAT");
        var actor = await db.Users.SingleAsync(x => x.Username == "staff1_1");
        await db.Entry(actor).ReloadAsync();
        actor.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();
        await AssertErrorAsync(staff, form, HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
        Assert.False(await db.BookingCodeSequences.AnyAsync());
    });

    [Fact]
    public Task CounterPreviewAndCreatePersistUatSnapshotsAndReplay() => WithScheduleAsync(async (db, host, seed, probe) =>
    {
        using var staff = NewClient(host);
        await SignInAsync(staff, "staff1_1");
        var form = FormPath(seed.BranchId, seed.Opening.CourtId, 21);
        var token = await TokenAsync(staff, form);
        var fields = SlotFields(seed.Opening.CourtId, seed.Opening.CustomerId);
        var before = await db.Bookings.CountAsync();
        var payments = await db.Payments.CountAsync();
        using (var preview = await PostAsync(staff, PreviewPath, token, fields))
        {
            preview.EnsureSuccessStatusCode();
            using var json = await JsonAsync(preview);
            var quote = json.RootElement;
            Assert.Equal((220000m, 22000m, 198000m, 60000m),
                (Money(quote, "originalAmount"), Money(quote, "discountAmount"), Money(quote, "finalAmount"), Money(quote, "depositAmount")));
            Assert.Equal(4, quote.GetProperty("blocks").GetArrayLength());
        }
        for (var i = 0; i < 5; i++)
        {
            using var warmup = await PostAsync(staff, PreviewPath, token, fields);
            warmup.EnsureSuccessStatusCode();
        }
        var elapsed = new List<double>();
        var commandElapsed = new List<double>();
        var commands = new HashSet<int>();
        for (var i = 0; i < 35; i++)
        {
            probe.Reset();
            var timer = Stopwatch.StartNew();
            using var measured = await PostAsync(staff, PreviewPath, token, fields);
            measured.EnsureSuccessStatusCode();
            using var body = await JsonAsync(measured);
            elapsed.Add(timer.Elapsed.TotalMilliseconds);
            commandElapsed.Add(probe.CommandMilliseconds);
            commands.Add(probe.Commands);
        }
        elapsed.Sort();
        commandElapsed.Sort();
        output.WriteLine(FormattableString.Invariant($"preview authenticated TestServer; fixtureBookings={before}; warmups=5; sequential=35; commands={Assert.Single(commands)}; p50Ms={elapsed[17]:F2}; p95Ms={elapsed[33]:F2}; maxMs={elapsed[^1]:F2}"));
        output.WriteLine(FormattableString.Invariant($"preview SQL driver execution sum per request (before reader consumption); p50Ms={commandElapsed[17]:F2}; p95Ms={commandElapsed[33]:F2}; maxMs={commandElapsed[^1]:F2}"));
        Assert.Equal(before, await db.Bookings.CountAsync());
        Assert.False(await db.BookingCodeSequences.AnyAsync());
        Assert.False(await db.BookingPriceDetails.AnyAsync());
        var payload = fields.Concat(new KeyValuePair<string, string>[] { new("name", "  Liên hệ fixture  "),
            new("phone", ""), new("notes", "Ghi chú fixture"), new("requestKey", Guid.NewGuid().ToString("N")) }).ToArray();
        using var created = await PostAsync(staff, CreatePath, token, payload);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdJson = await JsonAsync(created);
        var id = Int(createdJson.RootElement, "id");
        var row = await db.Bookings.AsNoTracking().SingleAsync(x => x.Id == id);
        Assert.Equal((BookingStatus.Pending, BookingType.Single, BookingChannel.Counter), (row.Status, row.BookingType, row.Channel));
        Assert.Equal(("Liên hệ fixture", "Ghi chú fixture", 198000m, 60000m, 0m, 1),
            (row.ContactName, row.Notes, row.FinalAmount, row.DepositAmount, row.PaidAmount, row.PriceRevision));
        Assert.StartsWith("BK20261209-", row.BookingCode);
        Assert.Null(row.ContactPhone);
        Assert.Null(row.DepositDeadlineAt);
        Assert.Null(row.HoldExpiresAt);
        Assert.Equal(4, await db.BookingPriceDetails.CountAsync(x => x.BookingId == id));
        using (var beforeChange = await PostAsync(staff, PreviewPath, token,
            SlotFields(seed.Opening.CourtId, seed.Opening.CustomerId, "18:30", "19:30")))
        {
            beforeChange.EnsureSuccessStatusCode();
            using var oldQuote = await JsonAsync(beforeChange);
            Assert.True(Money(oldQuote.RootElement, "depositAmount") > 0m);
        }
        var setting = await db.SystemSettings.SingleAsync(x => x.Key == "DepositPercent");
        setting.Value = "0";
        await db.SaveChangesAsync();
        using var replay = await PostAsync(staff, CreatePath, token,
            payload.Select(pair => pair.Key == "name" ? new KeyValuePair<string, string>("name", "Liên hệ fixture") : pair));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        using var replayJson = await JsonAsync(replay);
        Assert.True(replayJson.RootElement.GetProperty("isReplay").GetBoolean());
        Assert.Equal(id, Int(replayJson.RootElement, "id"));
        Assert.Equal(60000m, Money(replayJson.RootElement, "depositAmount"));
        using (var conflict = await PostAsync(staff, CreatePath, token, payload.Select(pair =>
            pair.Key == "notes" ? new KeyValuePair<string, string>("notes", "another value") : pair)))
            await AssertBookingProblem(conflict, 409, "IDEMPOTENCY_CONFLICT");
        using var zero = await PostAsync(staff, CreatePath, token, payload.Select(pair => pair.Key switch
        {
            "start" => new("start", "18:30"), "end" => new("end", "19:30"),
            "requestKey" => new("requestKey", Guid.NewGuid().ToString("N")), _ => pair
        }));
        Assert.Equal(HttpStatusCode.Created, zero.StatusCode);
        using var zeroJson = await JsonAsync(zero);
        Assert.Equal("Confirmed", zeroJson.RootElement.GetProperty("status").GetString());
        Assert.Equal(0m, Money(zeroJson.RootElement, "depositAmount"));
        Assert.Equal(before + 2, await db.Bookings.CountAsync());
        Assert.Equal(payments, await db.Payments.CountAsync());
        Assert.Equal("0900000001", await db.Customers.Where(x => x.Id == seed.Opening.CustomerId).Select(x => x.PhoneNumber).SingleAsync());
        Assert.Equal(2, await db.AuditLogs.CountAsync(x => x.Action == "Booking.Created" && x.Outcome == AuditOutcome.Succeeded));
    });

    [Fact]
    public Task CounterCustomerLookupAndQuickAddReuseScopeAndNormalizeDuplicates() => WithScheduleAsync(async (db, host, seed, _) =>
    {
        using var staff = NewClient(host);
        await SignInAsync(staff, "staff1_1");
        var foreignCustomer = await db.Customers.SingleAsync(x => x.PhoneNumber == "0900000002");
        foreignCustomer.OriginBranchId = seed.ForeignBranchId;
        await db.SaveChangesAsync();
        using var search = await staff.GetAsync("/api/customers/search?q=090000000");
        search.EnsureSuccessStatusCode();
        using var rows = await JsonAsync(search);
        Assert.Contains(rows.RootElement.EnumerateArray(), item => Int(item, "id") == seed.Opening.CustomerId);
        Assert.DoesNotContain(rows.RootElement.EnumerateArray(), item => Int(item, "id") == foreignCustomer.Id);
        var token = await TokenAsync(staff, FormPath(seed.BranchId, seed.Opening.CourtId, 21));
        using var exact = await PostAsync(staff, "/api/customers/exact-phone", token, [new("phone", "0900000002")]);
        exact.EnsureSuccessStatusCode();
        using var exactData = await JsonAsync(exact);
        Assert.Equal(foreignCustomer.Id, Int(exactData.RootElement, "id"));
        Assert.DoesNotContain(foreignCustomer.FullName, exactData.RootElement.GetRawText());
        Assert.False(exactData.RootElement.TryGetProperty("email", out JsonElement _));
        var proof = exactData.RootElement.GetProperty("bookingSelectionProof").GetGuid().ToString();
        var selected = SlotFields(seed.Opening.CourtId, foreignCustomer.Id).Append(new("lookupProof", proof)).ToArray();
        using (var preview = await PostAsync(staff, PreviewPath, token, selected))
            preview.EnsureSuccessStatusCode();
        var clock = (ScheduleClock)host.Services.GetRequiredService<TimeProvider>();
        clock.Advance(TimeSpan.FromMinutes(6));
        using (var expired = await PostAsync(staff, PreviewPath, token, selected))
            await AssertBookingProblem(expired, 403, "BKG_FORBIDDEN");
        using (var expiredCreate = await PostAsync(staff, CreatePath, token,
            [.. selected, new("name", "Liên hệ nhập tại quầy"), new("requestKey", Guid.NewGuid().ToString("N"))]))
            await AssertBookingProblem(expiredCreate, 403, "BKG_FORBIDDEN");
        using var renewed = await PostAsync(staff, "/api/customers/exact-phone", token, [new("phone", "0900000002")]);
        renewed.EnsureSuccessStatusCode();
        using var renewedData = await JsonAsync(renewed);
        var newProof = renewedData.RootElement.GetProperty("bookingSelectionProof").GetGuid().ToString();
        KeyValuePair<string, string>[] booking = [.. SlotFields(seed.Opening.CourtId, foreignCustomer.Id),
            new("lookupProof", newProof), new("name", "Liên hệ nhập tại quầy"), new("requestKey", Guid.NewGuid().ToString("N"))];
        using var created = await PostAsync(staff, CreatePath, token, booking);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var data = await JsonAsync(created);
        var bookingId = Int(data.RootElement, "id");
        var branch = seed.BranchId.ToString(CultureInfo.InvariantCulture);
        var outcomes = await Task.WhenAll(
            PostAsync(staff, "/api/customers/quick-add", token, [new("branchId", branch), new("name", "Khách tạo nhanh"), new("phone", "+84911112223")]),
            PostAsync(staff, "/api/customers/quick-add", token, [new("branchId", branch), new("name", "Khách tạo nhanh"), new("phone", "0911112223")]));
        try
        {
            Assert.Single(outcomes, x => x.StatusCode == HttpStatusCode.Created);
            await AssertBookingProblem(Assert.Single(outcomes, x => x.StatusCode == HttpStatusCode.Conflict), 409, "CUS_PHONE_DUP");
        }
        finally { foreach (var response in outcomes) response.Dispose(); }
        var added = await db.Customers.AsNoTracking().SingleAsync(x => x.PhoneNumber == "0911112223");
        Assert.Null(added.UserId);
        Assert.Null(added.PhoneVerifiedAt);
        Assert.Equal(seed.BranchId, added.OriginBranchId);
        Assert.Equal(0, added.TotalPoints);
        Assert.Equal(0, await db.MembershipTiers.Where(x => x.Id == added.MembershipTierId).Select(x => x.MinPoints).SingleAsync());
        clock.Advance(TimeSpan.FromMinutes(6));
        using var replay = await PostAsync(staff, CreatePath, token, booking);
        replay.EnsureSuccessStatusCode();
        using var replayData = await JsonAsync(replay);
        Assert.True(replayData.RootElement.GetProperty("isReplay").GetBoolean());
        Assert.Equal(bookingId, Int(replayData.RootElement, "id"));
    });

    [Fact]
    public Task CounterHttpOperatorsContendAndGapReturnsFieldWithoutWrites() => WithScheduleAsync(async (db, host, seed, _) =>
    {
        using var staff = NewClient(host);
        using var manager = NewClient(host);
        await SignInAsync(staff, "staff1_1");
        await SignInAsync(manager, "manager1");
        var court = seed.Opening.CourtId;
        var customer = seed.Opening.CustomerId;
        var day = Day.AddDays(5);
        db.Bookings.AddRange(
            NewBooking(court, customer, seed.Opening.CreatedByUserId!.Value, day.AddHours(8), day.AddHours(9), BookingStatus.Confirmed),
            NewBooking(court, customer, seed.Opening.CreatedByUserId!.Value, day.AddHours(11), day.AddHours(12), BookingStatus.Confirmed));
        await db.SaveChangesAsync();
        var before = await db.Bookings.CountAsync();
        var staffToken = await TokenAsync(staff, FormPath(seed.BranchId, court, 21));
        var managerToken = await TokenAsync(manager, FormPath(seed.BranchId, court, 21));
        using (var gap = await PostAsync(staff, PreviewPath, staffToken, SlotFields(court, customer, "09:30", "10:30")))
            await AssertBookingProblem(gap, 422, "BKG_GAP_30", "end");
        using (var adjacent = await PostAsync(staff, PreviewPath, staffToken, SlotFields(court, customer, "09:00", "10:00")))
            adjacent.EnsureSuccessStatusCode();
        Assert.Equal(before, await db.Bookings.CountAsync());
        KeyValuePair<string, string>[] Payload() =>
            [.. SlotFields(court, customer), new("name", "Khách fixture"), new("requestKey", Guid.NewGuid().ToString("N"))];
        var results = await Task.WhenAll(PostAsync(staff, CreatePath, staffToken, Payload()),
            PostAsync(manager, CreatePath, managerToken, Payload()));
        try
        {
            Assert.Single(results, x => x.StatusCode == HttpStatusCode.Created);
            var rejected = Assert.Single(results, x => x.StatusCode == HttpStatusCode.Conflict);
            using var problem = await JsonAsync(rejected);
            Assert.Contains(problem.RootElement.GetProperty("code").GetString(), new[] { "BKG_OVERLAP", "BKG_CONCURRENCY" });
        }
        finally { foreach (var response in results) response.Dispose(); }
        Assert.Equal(before + 1, await db.Bookings.CountAsync());
        Assert.Equal(1, await db.Bookings.CountAsync(x => x.CourtId == court && x.StartTime == day.AddHours(16.5)));
    });

    private static string FormPath(int branch, int court, int slot) =>
        $"/ops/bookings/new?branchId={branch}&court={court}&date={WednesdayDate}&slot={slot}";

    private static KeyValuePair<string, string>[] SlotFields(int court, int customer, string start = "16:30", string end = "18:30") =>
        [new("courtId", court.ToString(CultureInfo.InvariantCulture)), new("customerId", customer.ToString(CultureInfo.InvariantCulture)),
            new("date", WednesdayDate), new("start", start), new("end", end)];

    private static async Task AssertBookingProblem(HttpResponseMessage response, int status, string code, string? field = null)
    {
        Assert.Equal(status, (int)response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = await JsonAsync(response);
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
        Assert.True(Guid.TryParseExact(json.RootElement.GetProperty("traceId").GetString(), "N", out _));
        if (field is not null) Assert.Equal(field, json.RootElement.GetProperty("field").GetString());
    }
}

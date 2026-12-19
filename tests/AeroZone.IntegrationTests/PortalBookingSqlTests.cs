using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    [Fact]
    public async Task CustomerDraftExpiresAndRequiresFreshPriceAndActiveSession()
    {
        var clock = new ScheduleClock();
        await WithScheduleAsync(async (db, host, seed, _) =>
        {
            using var customer = NewClient(host);
            await SignInAsync(customer, "customer1");
            var token = await TokenAsync(customer, "/portal/search");
            KeyValuePair<string, string>[] fields = [new("branchId", seed.BranchId.ToString()), new("courtId", seed.Opening.CourtId.ToString()),
                new("date", "2026-12-09"), new("first", "21"), new("last", "24")];
            async Task<(string Revision, decimal Deposit)> Quote()
            {
                using var response = await PostAsync(customer, "/portal/pricing/preview", token, fields);
                response.EnsureSuccessStatusCode();
                using var json = await JsonAsync(response);
                return (json.RootElement.GetProperty("revision").GetString()!,
                    json.RootElement.GetProperty("quote").GetProperty("deposit").GetDecimal());
            }
            var (previous, originalDeposit) = await Quote();
            Assert.True(originalDeposit > 0);
            var setting = await db.SystemSettings.SingleAsync(x => x.Key == "DepositPercent");
            setting.Value = "0";
            await db.SaveChangesAsync();
            using var changed = await PostAsync(customer, "/portal/booking/draft", token, [..fields, new("revision", previous)]);
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
            var (revision, deposit) = await Quote();
            Assert.NotEqual(previous, revision);
            Assert.Equal(0m, deposit);
            async Task<string> Issue()
            {
                using var result = await PostAsync(customer, "/portal/booking/draft", token, [..fields, new("revision", revision)]);
                result.EnsureSuccessStatusCode();
                using var json = await JsonAsync(result);
                return json.RootElement.GetProperty("url").GetString()!;
            }
            var before = await SnapshotAsync(db);
            var url = await Issue();
            clock.Advance(TimeSpan.FromMinutes(20));
            using var expired = await customer.GetAsync(url);
            Assert.Equal(HttpStatusCode.NotFound, expired.StatusCode);
            var fresh = await Issue();
            // Login updated the user's rowversion through a separate runtime context.
            db.ChangeTracker.Clear();
            var user = await db.Users.SingleAsync(x => x.Username == "customer1");
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync();
            using var revoked = await customer.GetAsync(fresh);
            Assert.Equal(HttpStatusCode.Redirect, revoked.StatusCode);
            Assert.Equal(before, await SnapshotAsync(db));
        }, clock);
    }

    [Fact]
    public Task CustomerDraftIsPrivateAndDoesNotReserveOrWriteBooking() => WithScheduleAsync(async (db, host, seed, _) =>
    {
        using var customer = NewClient(host);
        using var second = NewClient(host);
        using var other = NewClient(host);
        using var staff = NewClient(host);
        await SignInAsync(customer, "customer1");
        await SignInAsync(second, "customer1");
        await SignInAsync(other, "customer2");
        await SignInAsync(staff, "staff1_1");
        var api = $"/api/availability?branchId={seed.ForeignBranchId}&date=2026-12-04";
        using var denied = await staff.GetAsync(api);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var before = await SnapshotAsync(db);
        var ledger = (await db.Payments.CountAsync(), await db.RefundRequests.CountAsync(), await db.PointTransactions.CountAsync());
        using var day = await customer.GetAsync(api);
        Assert.True(day.Headers.CacheControl?.NoStore);
        using var grid = await JsonAsync(day);
        foreach (var row in grid.RootElement.GetProperty("courts").EnumerateArray())
        {
            Assert.Equal(new[] { "id", "name", "slots", "type" }, row.EnumerateObject().Select(x => x.Name).Order());
            Assert.Equal(36, row.GetProperty("slots").GetArrayLength());
        }
        var token = await TokenAsync(customer, "/portal/search");
        KeyValuePair<string, string>[] fields = [new("branchId", seed.BranchId.ToString()), new("date", "2026-12-09"),
            new("courtId", seed.Opening.CourtId.ToString()), new("first", "21"), new("last", "24")];
        using var tampered = await PostAsync(customer, "/portal/pricing/preview", token, [..fields, new("finalAmount", "0")]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tampered.StatusCode);
        async Task<(string Url, string Revision)> Issue(HttpClient client, string csrf)
        {
            using var preview = await PostAsync(client, "/portal/pricing/preview", csrf, fields);
            preview.EnsureSuccessStatusCode();
            using var json = await JsonAsync(preview);
            var revision = json.RootElement.GetProperty("revision").GetString()!;
            using var draft = await PostAsync(client, "/portal/booking/draft", csrf, [..fields, new("revision", revision)]);
            draft.EnsureSuccessStatusCode();
            using var link = await JsonAsync(draft);
            return (link.RootElement.GetProperty("url").GetString()!, revision);
        }
        var mine = await Issue(customer, token);
        var theirs = await Issue(other, await TokenAsync(other, "/portal/search"));
        Assert.NotEqual(mine.Url, theirs.Url);
        Assert.Contains("Bản nháp", await customer.GetStringAsync(mine.Url));
        foreach (var foreign in new[] { second, other })
        {
            using var response = await foreign.GetAsync(mine.Url);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
        Assert.Equal(before, await SnapshotAsync(db));
        Assert.False(await db.BookingCodeSequences.AnyAsync());
        Assert.False(await db.BookingPriceDetails.AnyAsync());
        Assert.Equal(ledger, (await db.Payments.CountAsync(), await db.RefundRequests.CountAsync(), await db.PointTransactions.CountAsync()));
        var staffToken = await TokenAsync(staff, FormPath(seed.BranchId, seed.Opening.CourtId, 21));
        using var create = await PostAsync(staff, CreatePath, staffToken,
            [..SlotFields(seed.Opening.CourtId, seed.Opening.CustomerId), new("name", "Fixture"), new("requestKey", Guid.NewGuid().ToString("N"))]);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        using var stale = await PostAsync(customer, "/portal/booking/draft", token, [..fields, new("revision", mine.Revision)]);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("BKG_OVERLAP", await stale.Content.ReadAsStringAsync());
        Assert.Equal(before.Length + 1, await db.Bookings.CountAsync());
    });

    [Fact]
    public Task CustomerGridAndQuoteMeasureCommittedReads() => WithScheduleAsync(async (db, host, seed, probe) =>
    {
        using var customer = NewClient(host);
        await SignInAsync(customer, "customer1");
        var token = await TokenAsync(customer, "/portal/search");
        var count = await db.Bookings.CountAsync();
        foreach (var preview in new[] { false, true })
        {
            var elapsed = new List<double>();
            var sqlElapsed = new List<double>();
            var commands = new HashSet<int>();
            var bytes = 0;
            for (var i = -5; i < 35; i++)
            {
                probe.Reset();
                var timer = Stopwatch.StartNew();
                using var response = preview ? await PostAsync(customer, "/portal/pricing/preview", token,
                    [new("branchId", seed.BranchId.ToString()), new("date", "2026-12-09"), new("courtId", seed.Opening.CourtId.ToString()),
                    new("first", "21"), new("last", "24")]) : await customer.GetAsync($"/api/availability?branchId={seed.BranchId}&date=2026-12-04");
                response.EnsureSuccessStatusCode();
                bytes = (await response.Content.ReadAsByteArrayAsync()).Length;
                if (preview) Assert.Equal(0, probe.SynchronousCommands);
                if (i >= 0)
                {
                    elapsed.Add(timer.Elapsed.TotalMilliseconds);
                    sqlElapsed.Add(probe.CommandMilliseconds);
                    commands.Add(probe.Commands);
                }
            }
            elapsed.Sort();
            sqlElapsed.Sort();
            output.WriteLine(FormattableString.Invariant($"portal preview={preview}; fixtureBookings={count}; warmups=5; sequential=35; commands={Assert.Single(commands)}; bytes={bytes}; p50Ms={elapsed[17]:F2}; p95Ms={elapsed[33]:F2}; maxMs={elapsed[^1]:F2}"));
            output.WriteLine(FormattableString.Invariant($"portal preview={preview}; SQL driver duration before reader consumption p50Ms={sqlElapsed[17]:F2}; p95Ms={sqlElapsed[33]:F2}; maxMs={sqlElapsed[^1]:F2}"));
        }
    });
}

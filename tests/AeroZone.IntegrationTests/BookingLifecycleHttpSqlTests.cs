using System.Net;
using AeroZone.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    [Fact]
    public Task FinalSettlementHttpScopesMutationAndZeroReceipt() => WithScheduleAsync(async (db, host, seed, _) =>
    {
        using var guest = NewClient(host);
        using var customer = NewClient(host);
        using var staff = NewClient(host);
        using var manager = NewClient(host);
        await SignInAsync(customer, "customer1");
        await SignInAsync(staff, "staff1_1");
        await SignInAsync(manager, "manager2");
        var item = NewBooking(seed.Opening.CourtId, seed.Opening.CustomerId, seed.Opening.CreatedByUserId!.Value,
            Day.AddHours(8), Day.AddHours(9), BookingStatus.CheckedIn);
        item.OriginalAmount = item.FinalAmount = item.DepositAmount = 0;
        db.Bookings.Add(item);
        await db.SaveChangesAsync();

        var complete = $"/ops/bookings/{item.Id}/complete";
        var adjust = $"/ops/bookings/{item.Id}/completed-adjustments";
        var receipt = $"/ops/bookings/{item.Id}/settlement/receipt";
        var token = await TokenAsync(staff, "/ops/schedule");
        var foreignToken = await TokenAsync(manager, "/ops/schedule");
        KeyValuePair<string, string>[] fields = [new("rowVersion", Convert.ToBase64String(item.RowVersion)), new("idempotencyKey", "httpzero")];
        using (var response = await guest.PostAsync(complete, new FormUrlEncodedContent(fields)))
            await AssertBookingProblem(response, 401, "AUTH_REQUIRED");
        using (var response = await customer.PostAsync(complete, new FormUrlEncodedContent(fields)))
            await AssertBookingProblem(response, 403, "BKG_FORBIDDEN");
        using (var response = await staff.PostAsync(complete, new FormUrlEncodedContent(fields)))
            await AssertBookingProblem(response, 422, "VAL_CSRF");
        using (var response = await PostAsync(manager, complete, foreignToken, fields))
            await AssertBookingProblem(response, 403, "BKG_FORBIDDEN");
        using (var response = await PostAsync(staff, complete, token, [.. fields, new("points", "30")]))
            await AssertBookingProblem(response, 422, "VAL_FORMAT");
        using (var response = await PostAsync(staff, complete, token, [.. fields, new("amount", "1.5")]))
            await AssertBookingProblem(response, 422, "VAL_FORMAT");
        using (var response = await PostAsync(staff, complete, token, [.. fields, new("amount", "1"), new("paymentMethod", "Cash")]))
            await AssertBookingProblem(response, 422, "PAY_EXCEEDS");
        using (var response = await PostAsync(staff, receipt, token, [fields[1], new("operation", "CompleteBooking")]))
        {
            response.EnsureSuccessStatusCode();
            using var json = await JsonAsync(response);
            Assert.Equal("missing", json.RootElement.GetProperty("outcome").GetString());
        }
        using var success = await PostAsync(staff, complete, token, fields);
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        Assert.True(success.Headers.CacheControl?.NoStore);
        using var document = await JsonAsync(success);
        Assert.Equal("Completed", document.RootElement.GetProperty("status").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, document.RootElement.GetProperty("payment").ValueKind);
        Assert.True(document.RootElement.GetProperty("settlement").GetProperty("completedByRequest").GetBoolean());
        using (var response = await PostAsync(staff, receipt, token, [fields[1], new("operation", "CompleteBooking")]))
        {
            response.EnsureSuccessStatusCode();
            using var json = await JsonAsync(response);
            Assert.True(json.RootElement.GetProperty("isReplay").GetBoolean());
            Assert.Equal(System.Text.Json.JsonValueKind.Null, json.RootElement.GetProperty("payment").ValueKind);
        }
        using (var response = await PostAsync(staff, complete, token, [fields[0], new("idempotencyKey", "httpstale")]))
            await AssertBookingProblem(response, 409, "BKG_STALE");
        var updated = new KeyValuePair<string, string>("rowVersion", document.RootElement.GetProperty("rowVersion").GetString()!);
        using (var response = await PostAsync(staff, adjust, token, [updated, new("idempotencyKey", "httpadjust"), new("amount", "1"),
                   new("paymentMethod", "Cash"), new("operatorVerified", "true"), new("referenceCode", "verified"), new("reason", "fixture")]))
            await AssertBookingProblem(response, 403, "BKG_FORBIDDEN");
        using (var response = await PostAsync(staff, receipt, token, [fields[1], new("operation", "AdjustCompletedPayment")]))
            await AssertBookingProblem(response, 403, "BKG_FORBIDDEN");

        var rateLimited = false;
        for (var attempt = 0; attempt < 16; ++attempt)
        {
            using var response = await PostAsync(staff, complete, token, fields);
            if ((int)response.StatusCode != 429)
                continue;
            await AssertBookingProblem(response, 429, "BKG_RATE_LIMIT");
            Assert.NotNull(response.Headers.RetryAfter);
            rateLimited = true;
            break;
        }
        Assert.True(rateLimited);
        using (var response = await PostAsync(staff, adjust, token, [updated, new("idempotencyKey", "httpnewadjust"),
                   new("amount", "1"), new("paymentMethod", "Cash"), new("operatorVerified", "true"),
                   new("referenceCode", "verified"), new("reason", "fixture")]))
        {
            await AssertBookingProblem(response, 429, "BKG_RATE_LIMIT");
            Assert.NotNull(response.Headers.RetryAfter);
        }
        Assert.False(await db.Payments.AnyAsync(x => x.BookingId == item.Id));
        Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Operation == "CompleteBooking"));
    });

    [Fact]
    public Task LifecycleHttpValidatesAuthorityAndRecoversThePersistedPayment() => WithScheduleAsync(async (db, host, seed, _) =>
    {
        using var guest = NewClient(host);
        using var customer = NewClient(host);
        using var staff = NewClient(host);
        using var manager = NewClient(host);
        using var admin = NewClient(host);
        await SignInAsync(customer, "customer1");
        await SignInAsync(staff, "staff1_1");
        await SignInAsync(manager, "manager1");
        await SignInAsync(admin, "admin");
        var item = NewBooking(seed.Opening.CourtId, seed.Opening.CustomerId, seed.Opening.CreatedByUserId!.Value,
            Day.AddHours(9), Day.AddHours(10), BookingStatus.Pending);
        db.Bookings.Add(item);
        await db.SaveChangesAsync();

        var path = $"/ops/bookings/{item.Id}/payments";
        var statusPath = $"{path}/receipt";
        var checkInPath = $"/ops/bookings/{item.Id}/check-in";
        var token = await TokenAsync(staff, "/ops/schedule");
        var adminToken = await TokenAsync(admin, "/ops/schedule");
        var managerToken = await TokenAsync(manager, "/ops/schedule");
        KeyValuePair<string, string>[] evidence = [new("rowVersion", Convert.ToBase64String(item.RowVersion)), new("idempotencyKey", "httpdeposit")];
        KeyValuePair<string, string>[] fields = [.. evidence, new("amount", "30000"), new("paymentMethod", "Cash")];
        using (var response = await guest.PostAsync(path, new FormUrlEncodedContent(fields)))
            await AssertBookingProblem(response, 401, "AUTH_REQUIRED");
        using (var response = await customer.PostAsync(path, new FormUrlEncodedContent(fields)))
            await AssertBookingProblem(response, 403, "BKG_FORBIDDEN");
        using (var response = await staff.PostAsync(path, new FormUrlEncodedContent(fields)))
            await AssertBookingProblem(response, 422, "VAL_CSRF");
        using (var response = await PostAsync(staff, path, "incorrect", fields))
            await AssertBookingProblem(response, 422, "VAL_CSRF");
        using (var response = await PostAsync(staff, path, token, [.. fields, new("paymentType", "Final")]))
            await AssertBookingProblem(response, 422, "VAL_FORMAT");
        using (var response = await PostAsync(staff, path, token, fields.Select(x => x.Key == "amount" ? new("amount", "3.5") : x)))
            await AssertBookingProblem(response, 422, "VAL_FORMAT");
        using (var response = await PostAsync(manager, $"/ops/bookings/{seed.ForeignBooking.Id}/payments", managerToken, fields))
            await AssertBookingProblem(response, 403, "BKG_FORBIDDEN");
        using (var response = await PostAsync(admin, $"/ops/bookings/{seed.Opening.Id}/payments", adminToken, fields.Select(x =>
                   x.Key == "rowVersion" ? new("rowVersion", Convert.ToBase64String(seed.Opening.RowVersion)) : x)))
            await AssertBookingProblem(response, 409, "PAY_INVALID_STATE");
        using (var response = await PostAsync(staff, checkInPath, token, evidence))
            await AssertBookingProblem(response, 409, "BKG_INVALID_STATE");

        using var created = await PostAsync(staff, path, token, fields);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(created.Headers.CacheControl?.NoStore);
        using var newPayment = await JsonAsync(created);
        var record = newPayment.RootElement;
        Assert.Equal("Confirmed", record.GetProperty("status").GetString());
        Assert.Equal("30000", record.GetProperty("paidAmount").GetString());
        var paymentId = record.GetProperty("payment").GetProperty("id").GetInt32();
        using (var response = await PostAsync(staff, path, token, fields))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = await JsonAsync(response);
            Assert.True(json.RootElement.GetProperty("isReplay").GetBoolean());
            Assert.Equal(paymentId, json.RootElement.GetProperty("payment").GetProperty("id").GetInt32());
        }
        using (var response = await PostAsync(staff, path, token, fields.Select(x => x.Key == "idempotencyKey" ? new("idempotencyKey", "stale") : x)))
            await AssertBookingProblem(response, 409, "BKG_STALE");
        using (var response = await PostAsync(staff, statusPath, token, [evidence[1]]))
        {
            response.EnsureSuccessStatusCode();
            Assert.True(response.Headers.CacheControl?.NoStore);
            using var json = await JsonAsync(response);
            Assert.Equal(paymentId, json.RootElement.GetProperty("payment").GetProperty("id").GetInt32());
        }
        using (var response = await PostAsync(manager, statusPath, managerToken, [evidence[1]]))
        {
            response.EnsureSuccessStatusCode();
            using var json = await JsonAsync(response);
            Assert.Equal("missing", json.RootElement.GetProperty("outcome").GetString());
        }

        using (var panel = await staff.GetAsync($"/ops/bookings/{item.Id}/panel"))
        {
            using var json = await JsonAsync(panel);
            var actions = json.RootElement.GetProperty("actions");
            Assert.True(actions.GetProperty("canCheckIn").GetBoolean());
            Assert.False(actions.GetProperty("canRecordDeposit").GetBoolean());
            Assert.Equal(paymentId, actions.GetProperty("recentPayments")[0].GetProperty("id").GetInt32());
        }
        using var arrived = await PostAsync(staff, checkInPath, token,
            [new("rowVersion", record.GetProperty("rowVersion").GetString()!), evidence[1]]);
        arrived.EnsureSuccessStatusCode();
        using var arrival = await JsonAsync(arrived);
        Assert.Equal("CheckedIn", arrival.RootElement.GetProperty("status").GetString());
        Assert.Equal("2026-12-04T08:30:00", arrival.RootElement.GetProperty("checkedInAt").GetString());
        Assert.Equal(1, await db.Payments.CountAsync(x => x.BookingId == item.Id));

        var rateLimited = false;
        for (var attempt = 0; attempt < 16 && !rateLimited; attempt++)
        {
            using var response = await PostAsync(staff, path, token, fields);
            rateLimited = (int)response.StatusCode == 429;
            if (rateLimited)
            {
                await AssertBookingProblem(response, 429, "BKG_RATE_LIMIT");
                Assert.NotNull(response.Headers.RetryAfter);
            }
        }
        Assert.True(rateLimited);
        using var isolated = await PostAsync(manager, path, managerToken, fields);
        await AssertBookingProblem(isolated, 409, "BKG_STALE");
        var staleStaff = await db.Users.SingleAsync(x => x.Username == "staff1_1");
        await db.Entry(staleStaff).ReloadAsync();
        staleStaff.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();
        using var staleSession = await PostAsync(staff, statusPath, token, [evidence[1]]);
        await AssertBookingProblem(staleSession, 401, "AUTH_REQUIRED");
    });
}

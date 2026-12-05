using System.Net;
using System.Net.Http.Headers;
using AeroZone.Domain;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    [Fact]
    public Task CancellationHttpScopesOwnershipAndEnforcesCsrfAndRowVersion() => WithScheduleAsync(async (db, host, seed, _) =>
    {
        using var guest = NewClient(host);
        using var owner = NewClient(host);
        using var foreign = NewClient(host);
        using var staff = NewClient(host);
        await SignInAsync(owner, "customer1");
        await SignInAsync(foreign, "manager2");
        await SignInAsync(staff, "staff1_1");
        var customer = await db.Customers.SingleAsync(x => x.UserId != null && db.Users.Any(u => u.Id == x.UserId && u.Username == "customer1"));
        var owned = NewBooking(seed.Opening.CourtId, customer.Id, seed.Opening.CreatedByUserId!.Value,
            Day.AddDays(7).AddHours(16), Day.AddDays(7).AddHours(17), BookingStatus.Pending);
        var otherCustomer = await db.Customers.FirstAsync(x => x.Id != customer.Id && !x.IsWalkIn);
        var other = NewBooking(seed.Opening.CourtId, otherCustomer.Id, seed.Opening.CreatedByUserId.Value,
            Day.AddDays(7).AddHours(19), Day.AddDays(7).AddHours(20), BookingStatus.Pending);
        owned.CreatedAt = other.CreatedAt = Day.AddDays(-1);
        db.Bookings.AddRange(owned, other);
        await db.SaveChangesAsync();
        var portal = $"/portal/bookings/{owned.Id}/cancel";
        var operations = $"/ops/bookings/{owned.Id}/cancel";
        using (var response = await guest.GetAsync(portal))
            await AssertBookingProblem(response, 401, "AUTH_REQUIRED");
        using (var response = await owner.GetAsync($"/portal/bookings/{other.Id}/cancel"))
            await AssertBookingProblem(response, 404, "BKG_NOT_FOUND");
        using (var response = await foreign.GetAsync(operations))
            await AssertBookingProblem(response, 403, "BKG_FORBIDDEN");
        using (var page = await owner.GetAsync(portal))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.True(page.Headers.CacheControl?.NoStore);
            Assert.Contains(owned.BookingCode, await page.Content.ReadAsStringAsync());
        }
        using var previewRequest = new HttpRequestMessage(HttpMethod.Get, portal);
        previewRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var preview = await owner.SendAsync(previewRequest);
        using var quote = await JsonAsync(preview);
        var data = quote.RootElement;
        Assert.True(data.GetProperty("eligible").GetBoolean());
        var token = await TokenAsync(owner, portal);
        var staffToken = await TokenAsync(staff, "/ops/schedule");
        KeyValuePair<string, string>[] fields =
        [
            new("rowVersion", data.GetProperty("rowVersion").GetString()!), new("idempotencyKey", "ownerconfirm"),
            new("paid", data.GetProperty("paid").GetString()!), new("reserved", data.GetProperty("reserved").GetString()!),
            new("retention", data.GetProperty("retention").GetString()!), new("newRefund", data.GetProperty("newRefund").GetString()!)
        ];
        using (var response = await owner.PostAsync(portal, new FormUrlEncodedContent(fields)))
            await AssertBookingProblem(response, 422, "VAL_CSRF");
        using (var response = await PostAsync(staff, operations, staffToken, fields))
            await AssertBookingProblem(response, 422, "VAL_FORMAT");
        using (var response = await PostAsync(owner, portal, token, [.. fields.Skip(1), new("rowVersion", "AAAAAAAAAAA=")]))
            await AssertBookingProblem(response, 409, "BKG_STALE");
        using (var response = await PostAsync(owner, portal, token, fields))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
        using (var response = await PostAsync(owner, $"{portal}/receipt", token, [fields[1]]))
        {
            using var receipt = await JsonAsync(response);
            Assert.True(receipt.RootElement.GetProperty("isReplay").GetBoolean());
        }
        Assert.Equal(BookingStatus.Cancelled, await db.Bookings.Where(x => x.Id == owned.Id).Select(x => x.Status).SingleAsync());
        Assert.Equal(BookingStatus.Pending, await db.Bookings.Where(x => x.Id == other.Id).Select(x => x.Status).SingleAsync());
        Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Operation == "CancelBooking" && x.EntityId == owned.Id.ToString()));
    });
}

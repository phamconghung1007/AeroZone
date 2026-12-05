using System.Net;
using AeroZone.Domain;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static AeroZone.IntegrationTests.AuthenticationSqlTests;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    [Fact]
    public Task RecurringHttpEnforcesScopeCsrfAndReadsFixedCancellationPreview() => WithScheduleAsync(async (db, host, seed, _) =>
    {
        const string fixedPath = "/ops/fixed-schedules";
        const string walk = "/ops/bookings/walk-in";
        using var staff = NewClient(host);
        using var guest = NewClient(host);
        using var customer = NewClient(host);
        await AssertErrorAsync(guest, $"{walk}/availability?branchId={seed.BranchId}&durationMinutes=60",
            HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
        await SignInAsync(customer, "customer1");
        await AssertErrorAsync(customer, $"{walk}/availability?branchId={seed.BranchId}&durationMinutes=60",
            HttpStatusCode.Forbidden, "BKG_FORBIDDEN");
        await SignInAsync(staff, "staff1_1");
        await AssertErrorAsync(staff, $"{walk}/availability?branchId={seed.ForeignBranchId}&durationMinutes=60",
            HttpStatusCode.Forbidden, "BKG_FORBIDDEN");
        var token = await TokenAsync(staff, fixedPath);
        var input = new Dictionary<string, string>
        {
            ["courtId"] = seed.Opening.CourtId.ToString(), ["weekday"] = "3", ["startDate"] = "2026-12-16",
            ["startTime"] = "19:00", ["endTime"] = "20:00", ["customerId"] = seed.Opening.CustomerId.ToString(),
            ["name"] = "Khách đặt lịch", ["requestKey"] = "httpfixed"
        };
        using (var withoutToken = await staff.PostAsync(fixedPath, new FormUrlEncodedContent(input)))
            await AssertBookingProblem(withoutToken, 422, "VAL_CSRF");
        using (var preview = await PostAsync(staff, fixedPath + "/preview", token, input.Where(x => x.Key != "requestKey")))
        {
            preview.EnsureSuccessStatusCode();
            Assert.True(preview.Headers.CacheControl?.NoStore);
            using var json = await JsonAsync(preview);
            Assert.Equal(4, json.RootElement.GetProperty("weeks").GetArrayLength());
        }
        Assert.Empty(await db.FixedSchedules.ToArrayAsync());
        using var creation = await PostAsync(staff, fixedPath, token, input);
        Assert.Equal(HttpStatusCode.Created, creation.StatusCode);
        using var data = await JsonAsync(creation);
        var id = data.RootElement.GetProperty("scheduleId").GetInt32();
        using var previewCancel = await staff.GetAsync($"{fixedPath}/{id}/preview-cancel");
        previewCancel.EnsureSuccessStatusCode();
        using var cancellation = await JsonAsync(previewCancel);
        var values = cancellation.RootElement;
        var cancel = new Dictionary<string, string>
        {
            ["rowVersion"] = values.GetProperty("version").GetString()!,
            ["confirmation"] = values.GetProperty("confirmation").GetString()!,
            ["reason"] = "Đổi kế hoạch",
            ["requestKey"] = "httpfixedcancel"
        };
        using var confirmed = await PostAsync(staff, $"{fixedPath}/{id}/cancel", token, cancel);
        confirmed.EnsureSuccessStatusCode();
        using var cancelled = await JsonAsync(confirmed);
        Assert.Equal(4, cancelled.RootElement.GetProperty("cancelledCount").GetInt32());
        Assert.Equal(4, await db.Bookings.CountAsync(x => x.FixedScheduleId == id && x.Status == BookingStatus.Cancelled));
    });
}

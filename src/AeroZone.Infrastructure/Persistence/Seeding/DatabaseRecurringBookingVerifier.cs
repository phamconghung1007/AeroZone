using System.Globalization;
using System.Text.Json;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Persistence.Seeding.DatabaseSchemaVerifier;

namespace AeroZone.Infrastructure.Persistence.Seeding;

public sealed partial class DatabaseVerifier
{
    private static async Task VerifyRecurringBookingsAsync(AppDbContext db, int anonymousCustomer, CancellationToken ct)
    {
        var schedules = await db.FixedSchedules.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var bookings = await db.Bookings.AsNoTracking().Where(x => x.FixedScheduleId != null || x.BookingType != BookingType.Single ||
            x.CustomerId == anonymousCustomer).ToDictionaryAsync(x => x.Id, ct);
        var refunds = await db.RefundRequests.AsNoTracking()
            .Where(x => x.BookingId != null && db.Bookings.Any(b => b.Id == x.BookingId && b.FixedScheduleId != null))
            .Select(x => new { x.Id, x.BookingId }).ToDictionaryAsync(x => x.Id, x => x.BookingId, ct);
        foreach (var schedule in schedules.Values)
        {
            var dates = FixedScheduleRules.Occurrences(new(schedule.CourtId, schedule.DayOfWeek, schedule.StartMinute,
                schedule.EndMinute, schedule.StartDate));
            Require(dates.IsSuccess && schedule.EndDate == schedule.StartDate.AddDays(21) &&
                schedule.CustomerId != anonymousCustomer, "Invalid four-week FixedSchedule.");
        }
        var occurrences = new HashSet<(int Id, DateTime Start)>();
        foreach (var booking in bookings.Values)
        {
            if (booking.BookingType == BookingType.Fixed && booking.FixedScheduleId is int id &&
                schedules.TryGetValue(id, out var schedule))
            {
                var date = DateOnly.FromDateTime(booking.StartTime);
                Require(booking.Channel == BookingChannel.System && booking.CustomerId == schedule.CustomerId &&
                    booking.CourtId == schedule.CourtId && date >= schedule.StartDate && date <= schedule.EndDate &&
                    (date.DayNumber - schedule.StartDate.DayNumber) % 7 == 0 &&
                    booking.StartTime == date.ToDateTime(TimeOnly.MinValue).AddMinutes(schedule.StartMinute) &&
                    booking.EndTime == date.ToDateTime(TimeOnly.MinValue).AddMinutes(schedule.EndMinute) &&
                    occurrences.Add((id, booking.StartTime)), "Invalid FixedSchedule booking occurrence.");
            }
            else
            {
                Require(booking.BookingType == BookingType.WalkIn && booking.FixedScheduleId is null &&
                    booking.Channel == BookingChannel.Counter && booking.DepositAmount == 0 &&
                    booking.Status is BookingStatus.CheckedIn or BookingStatus.Completed &&
                    booking.CheckedInAt == booking.CreatedAt &&
                    booking.StartTime == BookingTimeRules.WalkInStart(booking.CreatedAt) &&
                    booking.EndTime > booking.CreatedAt &&
                    (booking.CustomerId != anonymousCustomer || booking.DiscountPercent == 0), "Invalid WalkIn booking.");
            }
        }

        var blocks = await db.BookingPriceDetails.AsNoTracking().Where(x => x.IsCurrent &&
            db.Bookings.Any(b => b.Id == x.BookingId && (b.BookingType == BookingType.Fixed || b.BookingType == BookingType.WalkIn)))
            .OrderBy(x => x.StartTime).ToArrayAsync(ct);
        var prices = blocks.ToLookup(x => x.BookingId);
        foreach (var booking in bookings.Values)
            VerifyRecurringPrice(booking, prices[booking.Id].ToArray());

        var receiptRows = await db.AuditLogs.AsNoTracking().Where(x => x.Operation == "CreateFixedSchedule" ||
            x.Operation == "CancelFixedSchedule" || x.Operation == "CreateWalkInBooking").ToArrayAsync(ct);
        foreach (var audit in receiptRows)
        {
            var idValid = int.TryParse(audit.EntityId, NumberStyles.None, CultureInfo.InvariantCulture, out var id);
            Require(idValid && audit.UserId is > 0 && audit.ActorKey == $"U:{audit.UserId.Value.ToString(CultureInfo.InvariantCulture)}" &&
                audit.Outcome == AuditOutcome.Succeeded && BookingRequest.IsValidKey(audit.RequestKey) &&
                audit.ResultJson is { Length: > 0 and <= 4000 }, "Invalid recurring booking receipt identity.");
            try
            {
                if (audit.Operation == "CreateWalkInBooking")
                {
                    using var json = JsonDocument.Parse(audit.ResultJson!);
                    Require(audit.EntityType == "Booking" && json.RootElement.TryGetProperty("BookingId", out var value) &&
                        value.TryGetInt32(out var walkId) && walkId == id &&
                        bookings.TryGetValue(id, out var walk) && walk.BookingType == BookingType.WalkIn,
                        "WalkIn receipt does not reference a WalkIn booking.");
                    continue;
                }
                Require(audit.EntityType == "FixedSchedule" && schedules.ContainsKey(id), "Fixed receipt has no schedule.");
                var linked = bookings.Values.Where(x => x.FixedScheduleId == id).ToDictionary(x => x.Id);
                if (audit.Operation == "CreateFixedSchedule")
                {
                    var receipt = JsonSerializer.Deserialize<FixedCreated>(audit.ResultJson!);
                    Require(receipt is { Weeks.Count: 4 } && receipt.ScheduleId == id && !receipt.IsReplay,
                        "Invalid fixed creation receipt.");
                    Require(receipt!.Weeks.Select(x => x.Date).SequenceEqual(Enumerable.Range(0, 4)
                        .Select(week => schedules[id].StartDate.AddDays(7 * week))) &&
                        receipt.Weeks.Select(x => x.BookingId).OfType<int>().Order().SequenceEqual(linked.Keys.Order()) &&
                        receipt.Weeks.All(week => week.BookingId is int key
                            ? linked.TryGetValue(key, out var booking) && booking.BookingCode == week.BookingCode &&
                                DateOnly.FromDateTime(booking.StartTime) == week.Date && week.SkipCode is null
                            : week.BookingCode is null && !string.IsNullOrEmpty(week.SkipCode)),
                        "Fixed creation receipt does not match generated bookings and skipped dates.");
                }
                else
                {
                    var receipt = JsonSerializer.Deserialize<FixedCancelled>(audit.ResultJson!);
                    Require(receipt is not null && receipt.ScheduleId == id && !schedules[id].IsActive &&
                        receipt.Weeks.Select(x => x.BookingId).Order().SequenceEqual(linked.Keys.Order()) &&
                        receipt.Weeks.All(week => (!week.Cancelled || linked[week.BookingId].Status == BookingStatus.Cancelled) &&
                            (week.RefundId is not int refundId || week.Cancelled && refunds.TryGetValue(refundId, out var bookingId) &&
                                bookingId == week.BookingId)), "Fixed cancellation receipt does not match bookings and refund sources.");
                }
            }
            catch (JsonException)
            {
                Require(false, "Unreadable recurring booking receipt.");
            }
        }
    }

    private static void VerifyRecurringPrice(Booking booking, BookingPriceDetail[] blocks)
    {
        var original = Math.Round(blocks.Sum(x => x.Amount), 0, MidpointRounding.AwayFromZero);
        var final = Math.Round(original * (1m - booking.DiscountPercent / 100m), 0, MidpointRounding.AwayFromZero);
        var deposit = booking.BookingType == BookingType.WalkIn ? 0m :
            Math.Min(final, Math.Ceiling(final * booking.DepositPercentSnapshot / 100_000m) * 1000m);
        Require(booking.PriceRevision == 1 && blocks.Length == (int)(booking.EndTime - booking.StartTime).TotalMinutes / 30 &&
            original == booking.OriginalAmount && final == booking.FinalAmount && deposit == booking.DepositAmount &&
            blocks.Select((block, index) => block.Revision == 1 && block.StartTime == booking.StartTime.AddMinutes(index * 30) &&
                block.EndTime == block.StartTime.AddMinutes(30) && block.Amount == block.PricePerHour / 2m).All(x => x),
            "Recurring booking price snapshot or blocks do not match.");
    }
}

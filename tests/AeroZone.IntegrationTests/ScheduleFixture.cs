using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AeroZone.IntegrationTests;

public sealed partial class ScheduleSqlTests
{
    private static int fixtureNumber;
    private sealed record ScheduleSeed(int BranchId, int ForeignBranchId, int EmptyBranchId,
        Booking Opening, Booking Closing, Booking ForeignBooking);

    private static async Task<ScheduleSeed> AddScheduleAsync(AppDbContext db)
    {
        var actor = await db.Users.SingleAsync(x => x.Username == "manager1");
        var customer = await db.Customers.SingleAsync(x => x.PhoneNumber == "0900000001");
        var branch = actor.BranchId!.Value;
        var courts = await db.Courts.Where(x => x.BranchId == branch).OrderBy(x => x.Id).ToArrayAsync();
        var other = await db.Courts.Where(x => x.BranchId != branch).OrderBy(x => x.Id).FirstAsync();
        var emptyBranch = await db.Branches.Where(x => x.Id != branch && x.Id != other.BranchId).SingleAsync();
        foreach (var court in await db.Courts.Where(x => x.BranchId == emptyBranch.Id).ToArrayAsync())
            court.IsActive = false;
        var inactive = new Court { Name = "Sân fixture ngừng hoạt động", CourtType = CourtType.Standard, BranchId = branch };
        db.Courts.Add(inactive);
        await db.SaveChangesAsync();

        Booking At(Court court, double start, double end, BookingStatus status, int day = 0) =>
            NewBooking(court.Id, customer.Id, actor.Id, Day.AddDays(day).AddHours(start), Day.AddDays(day).AddHours(end), status);

        var opening = At(courts[0], 6, 7, BookingStatus.Pending);
        opening.Channel = BookingChannel.Online;
        opening.ContactName = Contact;
        opening.ContactPhone = Phone;
        opening.PaidAmount = 35000m;
        opening.DepositDeadlineAt = opening.HoldExpiresAt = Day.AddHours(5);
        var closing = At(courts[5], 22, 24, BookingStatus.Confirmed);
        closing.OriginalAmount = closing.FinalAmount = closing.DepositAmount = 0m;
        var foreign = At(other, 9, 10, BookingStatus.Pending);
        foreign.ContactName = "Liên hệ chi nhánh khác";
        var completed = At(courts[3], 6, 7, BookingStatus.Completed);
        completed.PaidAmount = completed.FinalAmount;
        var partial = At(courts[1], 10, 12, BookingStatus.Confirmed);
        partial.PaidAmount = 40000m;
        db.Bookings.AddRange(opening, closing, foreign, completed, partial,
            At(courts[2], 8, 9, BookingStatus.CheckedIn),
            At(courts[4], 6, 7, BookingStatus.NoShow),
            At(courts[0], 15, 17, BookingStatus.Pending),
            At(courts[0], 18, 19, BookingStatus.Cancelled),
            At(inactive, 9, 10, BookingStatus.Confirmed),
            At(courts[5], 6, 7, BookingStatus.Pending, 1));
        db.Bookings.AddRange(from day in Enumerable.Range(1, 24)
                             from court in courts
                             select At(court, 13, 14, BookingStatus.NoShow, -day));
        await db.SaveChangesAsync();
        db.Payments.AddRange(new[] { opening, partial, completed }.Select(row => new Payment
        {
            BookingId = row.Id, Amount = row.PaidAmount, PaymentMethod = PaymentMethod.Cash,
            PaymentType = row.Status == BookingStatus.Completed ? PaymentType.Final : PaymentType.Deposit,
            PaymentTime = row.Status == BookingStatus.Completed ? row.EndTime : row.StartTime.AddHours(-2), CreatedByUserId = actor.Id
        }));
        db.RefundRequests.Add(new RefundRequest
        {
            BookingId = opening.Id, Amount = 10000m, Status = RefundStatus.Pending,
            Reason = "Khoản giữ chỗ dùng để kiểm tra hiển thị", RequestedAt = Day.AddHours(4.5), RequestedByUserId = actor.Id
        });
        await db.SaveChangesAsync();
        return new(branch, other.BranchId, emptyBranch.Id, opening, closing, foreign);
    }

    private static Booking NewBooking(int court, int customer, int actor, DateTime start, DateTime end, BookingStatus status) => new()
    {
        BookingCode = $"BK{start:yyyyMMdd}-{Interlocked.Increment(ref fixtureNumber):D3}",
        CourtId = court, CustomerId = customer, CreatedByUserId = actor,
        StartTime = start, EndTime = end, CreatedAt = start.AddDays(-1),
        BookingType = BookingType.Single, Channel = BookingChannel.Counter, Status = status,
        ContactName = "Khách thử nghiệm", OriginalAmount = 100000m, FinalAmount = 90000m, DiscountPercent = 10m,
        DepositAmount = 30000m, DepositPercentSnapshot = 30m, DepositDeadlineHoursSnapshot = 2, FreeCancelHoursSnapshot = 24,
        NoShowGraceMinutesSnapshot = 15, PriceRevision = 1,
        CheckedInAt = status is BookingStatus.CheckedIn or BookingStatus.Completed ? start : null,
        CompletedAt = status == BookingStatus.Completed ? end : null,
        CancelledAt = status == BookingStatus.Cancelled ? start.AddHours(-2) : null,
        CancelReason = status == BookingStatus.Cancelled ? "Fixture" : null
    };
}

using System.Data;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AeroZone.Infrastructure.Bookings;

internal sealed class SqlScheduleService(ManagementStore store, IClock clock, ILogger<SqlScheduleService> logger)
    : IScheduleService, IScheduleSubscription
{
    internal static readonly Error Invalid = new("VAL_FORMAT", "Chi nhánh hoặc ngày không hợp lệ.");
    internal static readonly Error Missing = new("SCHEDULE_NOT_FOUND", "Không tìm thấy lịch hoặc đơn đặt sân.");
    internal static readonly Error Corrupt = new("BKG_INVALID_STATE", "Dữ liệu lịch sân chưa nhất quán. Vui lòng tải lại.");
    internal static readonly Error Unavailable = new("SCHEDULE_UNAVAILABLE", "Chưa thể đọc lịch sân. Vui lòng thử lại.");

    public async Task<Result<bool>> CanJoinAsync(CurrentUserIdentity identity, string stamp, int branchId, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var actor = await store.ReadOperationsActorAsync(db, identity, stamp, ct);
        if (actor is null)
            return Result<bool>.Fail(BookingReads.Forbidden);
        return Result<bool>.Ok(branchId > 0 && ManagementStore.InBranch(actor, branchId) &&
            await db.Branches.AnyAsync(x => x.Id == branchId && x.IsActive, ct));
    }

    public Task<Result<ScheduleBranchList>> ListBranchesAsync(CancellationToken ct) =>
        ReadScopedAsync(async (db, branchId) =>
        {
            var branches = await ActiveBranches(db, branchId).OrderBy(x => x.Name).ThenBy(x => x.Id)
                .Select(x => new BranchChoice(x.Id, x.Name, x.IsActive)).ToArrayAsync(ct);
            return Result<ScheduleBranchList>.Ok(new(branches, branchId is null));
        }, ct);

    public Task<Result<ScheduleDay>> ReadAsync(int branchId, DateOnly date, CancellationToken ct) =>
        ReadScopedAsync(async (db, scope) =>
        {
            if (branchId <= 0 || date == DateOnly.MaxValue)
                return Result<ScheduleDay>.Fail(Invalid);
            if (scope is not null && branchId != scope)
                return Result<ScheduleDay>.Fail(BookingReads.Forbidden);
            if (!await ActiveBranches(db, branchId).AnyAsync(ct))
                return Result<ScheduleDay>.Fail(Missing);

            var activeCourts = db.Courts.AsNoTracking().Where(x => x.IsActive && x.BranchId == branchId);
            var courts = await activeCourts.OrderBy(x => x.Name).ThenBy(x => x.Id)
                .Select(x => new ScheduleCourt(x.Id, x.Name, x.CourtType)).ToArrayAsync(ct);
            if (courts.Any(x => !Enum.IsDefined(x.Type)))
                return Corrupted<ScheduleDay>();

            var day = date.ToDateTime(TimeOnly.MinValue);
            var close = date.AddDays(1).ToDateTime(TimeOnly.MinValue);
            var openRefunds = OpenRefunds(db);
            var rows = await (from booking in db.Bookings.AsNoTracking()
                              join court in activeCourts on booking.CourtId equals court.Id
                              where booking.Status != BookingStatus.Cancelled && booking.StartTime < close &&
                                    (booking.StartTime >= day || booking.EndTime > day)
                              orderby booking.CourtId, booking.StartTime, booking.Id
                              select new
                              {
                                  booking.Id, booking.BookingCode, booking.CourtId, booking.StartTime, booking.EndTime,
                                  booking.Status, booking.ContactName, booking.ContactPhone, booking.FinalAmount,
                                  booking.PaidAmount, booking.DepositAmount, booking.RowVersion,
                                  Reserved = openRefunds.Where(x => x.BookingId == booking.Id).Sum(x => (decimal?)x.Amount) ?? 0m
                              }).ToArrayAsync(ct);

            var bookings = new List<ScheduleBooking>(rows.Length);
            var previousCourt = 0;
            var previousEnd = 0;
            foreach (var row in rows)
            {
                var geometry = ScheduleGeometry.Locate(date, new(row.Id, row.CourtId, row.StartTime, row.EndTime, row.Status));
                if (geometry is not { } slots || row.CourtId == previousCourt && slots.StartSlot < previousEnd)
                    return Corrupted<ScheduleDay>();
                previousCourt = row.CourtId;
                previousEnd = slots.StartSlot + slots.SpanSlots;
                bookings.Add(new(row.Id, row.BookingCode, row.CourtId, slots.StartSlot, slots.SpanSlots, row.Status,
                    row.ContactName, row.ContactPhone, row.FinalAmount, row.PaidAmount, row.DepositAmount, row.Reserved,
                    row.RowVersion));
            }

            var serverNow = new DateTimeOffset(BookingReads.LocalSecond(clock.Now), TimeSpan.FromHours(7));
            return Result<ScheduleDay>.Ok(new(branchId, date, serverNow, courts, bookings));
        }, ct);

    public Task<Result<ScheduleBookingDetail>> ReadBookingAsync(int id, CancellationToken ct) =>
        ReadScopedAsync(async (db, scope) =>
        {
            // Find candidate IDs with statement-scoped shared locks, then take the authoritative
            // read locks in Branch → Court → Booking order. Recheck the booking's court in the projection.
            var location = await db.Database.SqlQuery<PanelLocation>($"""
                SELECT b.[CourtId], c.[BranchId]
                FROM dbo.Bookings AS b WITH (READCOMMITTEDLOCK)
                JOIN dbo.Courts AS c WITH (READCOMMITTEDLOCK) ON c.[Id] = b.[CourtId]
                WHERE b.[Id] = {id}
                """).SingleOrDefaultAsync(ct);
            if (location is null)
                return Result<ScheduleBookingDetail>.Fail(Missing);
            if (scope is not null && location.BranchId != scope)
                return Result<ScheduleBookingDetail>.Fail(BookingReads.Forbidden);

            var branch = await ActiveBranches(db, location.BranchId).Select(x => x.Name).SingleOrDefaultAsync(ct);
            if (branch is null)
                return Result<ScheduleBookingDetail>.Fail(Missing);
            var court = await db.Courts.AsNoTracking()
                .Where(x => x.Id == location.CourtId && x.BranchId == location.BranchId && x.IsActive)
                .Select(x => x.Name).SingleOrDefaultAsync(ct);
            if (court is null)
                return Result<ScheduleBookingDetail>.Fail(Missing);

            var openRefunds = OpenRefunds(db);
            var data = await db.Bookings.AsNoTracking()
                .Where(x => x.Id == id && x.CourtId == location.CourtId)
                .Select(booking => new { Booking = booking,
                    Reserved = openRefunds.Where(x => x.BookingId == booking.Id).Sum(x => (decimal?)x.Amount) ?? 0m })
                .SingleOrDefaultAsync(ct);
            if (data is null)
                return Result<ScheduleBookingDetail>.Fail(Missing);
            var item = data.Booking;
            if (!Enum.IsDefined(item.BookingType) || !Enum.IsDefined(item.Channel) ||
                !BookingOccupancyRules.IsValidStoredInterval(new(item.Id, location.CourtId, item.StartTime, item.EndTime, item.Status)))
                return Corrupted<ScheduleBookingDetail>();

            const int historyPageSize = 50;
            var payments = await db.Payments.AsNoTracking().Where(x => x.BookingId == id)
                .OrderByDescending(x => x.PaymentTime).ThenByDescending(x => x.Id).Take(historyPageSize + 1)
                .Select(x => new SchedulePaymentRow(x.Id, x.PaymentType, x.PaymentMethod, x.Amount, x.PaymentTime)).ToArrayAsync(ct);
            var now = new DateTimeOffset(BookingReads.LocalSecond(clock.Now), TimeSpan.FromHours(7));
            var deadline = item.Status == BookingStatus.Pending ? BookingLifecycleRules.CheckDepositDeadline(item.Channel,
                item.CreatedAt, item.StartTime, item.DepositDeadlineAt, item.HoldExpiresAt, now, item.PayRef is not null) : null;
            var canDeposit = item.Status == BookingStatus.Pending && deadline is null && item.DepositAmount > 0 && item.FinalAmount > item.PaidAmount;
            var checkedIn = item.Status == BookingStatus.CheckedIn && item.CheckedInAt is not null && item.CompletedAt is null;
            var completed = item.Status == BookingStatus.Completed && item.CompletedAt is not null;
            var canCompleteWithoutPayment = checkedIn && item.PaidAmount - data.Reserved >= item.FinalAmount;
            var canCollectFinal = checkedIn && !canCompleteWithoutPayment && item.PaidAmount < item.FinalAmount;
            var bookingPoints = completed ? await db.PointTransactions.AsNoTracking().Where(x => x.BookingId == id &&
                x.CustomerId == item.CustomerId).SumAsync(x => (long)x.Points, ct) : 0;
            var actions = new ScheduleBookingActions(Convert.ToBase64String(item.RowVersion), now, item.CheckedInAt, item.NoShowGraceMinutesSnapshot,
                canDeposit, canDeposit && item.PayRef is null, BookingLifecycleRules.PlanCheckIn(item.BookingType, item.Status,
                    item.StartTime, item.EndTime, item.NoShowGraceMinutesSnapshot, now).IsSuccess, deadline?.Code == "PAY_INVALID_STATE",
                payments.Take(historyPageSize).ToArray(), payments.Length > historyPageSize, item.CompletedAt,
                canCollectFinal, canCompleteWithoutPayment, item.PayRef is null, completed && item.PaidAmount < item.FinalAmount,
                bookingPoints);
            return Result<ScheduleBookingDetail>.Ok(new(item.Id, item.BookingCode, branch, court, item.StartTime, item.EndTime,
                item.BookingType, item.Channel, item.Status, item.ContactName, item.ContactPhone, item.OriginalAmount, item.DiscountPercent,
                item.FinalAmount, item.DepositAmount, item.PaidAmount, data.Reserved, item.DepositDeadlineAt, actions));
        }, ct);

    private async Task<Result<T>> ReadScopedAsync<T>(Func<AppDbContext, int?, Task<Result<T>>> read, CancellationToken ct)
    {
        try
        {
            await using var db = await store.OpenAsync(ct);
            // Hold shared read locks only for the bounded projection so actor, court and booking rows
            // describe one committed state. Readers never acquire booking mutation application locks.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var actor = await BookingReads.ActorAsync(store, db, BookingChannel.Counter, BookingReads.LocalSecond(clock.Now), ct);
            if (actor is null || actor.Role != Role.Admin && actor.BranchId is null)
                return Result<T>.Fail(BookingReads.Forbidden);
            var result = await read(db, actor.Role == Role.Admin ? null : actor.BranchId);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (SqlException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Operations schedule SQL read did not complete.");
            return Result<T>.Fail(Unavailable);
        }
        catch (InvalidOperationException) when (!ct.IsCancellationRequested)
        {
            // EF enum conversion throws for an unrecognized persisted string. Do not log its value.
            return Corrupted<T>();
        }
    }

    private Result<T> Corrupted<T>()
    {
        logger.LogWarning("Operations schedule contains invalid persisted data.");
        return Result<T>.Fail(Corrupt);
    }

    private static IQueryable<Domain.Entities.Branch> ActiveBranches(AppDbContext db, int? scope) =>
        db.Branches.AsNoTracking().Where(x => x.IsActive && (scope == null || x.Id == scope));

    private static IQueryable<Domain.Entities.RefundRequest> OpenRefunds(AppDbContext db) =>
        db.RefundRequests.AsNoTracking().Where(x => x.Status == RefundStatus.Pending || x.Status == RefundStatus.Approved);

    private sealed record PanelLocation(int CourtId, int BranchId);
}

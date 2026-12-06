using System.Data;
using System.Globalization;
using System.Text.Json;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Bookings.BookingReads;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Bookings;

internal sealed class SqlBookingMaintenance(ManagementStore store, IClock clock, BookingNotifications notifications)
    : IBookingMaintenance
{
    internal const string ExpiryAction = "Booking.DepositExpired";
    internal const string NoShowAction = "Booking.NoShow";
    private static readonly Error Busy = new("BKG_CONCURRENCY", "Chưa thể xử lý đơn tự động.");
    private static readonly Error Unknown = new("BKG_COMMIT_UNKNOWN", "Chưa xác định kết quả xử lý tự động.");

    public async Task<int[]> FindDueAsync(int afterId, int limit, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var now = LocalSecond(clock.Now);
        var bookings = db.Bookings.AsNoTracking().Where(x => x.Id > afterId && x.BookingType != BookingType.WalkIn);
        var online = bookings.Where(x => x.Status == BookingStatus.Pending && x.Channel == BookingChannel.Online && x.HoldExpiresAt <= now);
        var counter = bookings.Where(x => x.Status == BookingStatus.Pending &&
            (x.Channel == BookingChannel.Counter || x.Channel == BookingChannel.System) && x.StartTime <= now);
        var noShow = bookings.Where(x => x.Status == BookingStatus.Confirmed && x.StartTime <= now &&
            (x.EndTime <= now || x.StartTime.AddMinutes(x.NoShowGraceMinutesSnapshot) < now));
        return await online.Select(x => x.Id).Concat(counter.Select(x => x.Id)).Concat(noShow.Select(x => x.Id))
            .OrderBy(id => id).Take(Math.Clamp(limit, 1, 128)).ToArrayAsync(ct);
    }

    public async Task<Result<bool>> ProcessAsync(int bookingId, CancellationToken ct)
    {
        var correlation = Guid.NewGuid().ToString("N");
        for (var retry = 0; ; retry++)
        {
            ScheduleChange? committing = null;
            try
            {
                var result = await AttemptAsync(bookingId, correlation, change => committing = change, ct);
                if (result.Data && committing is not null)
                    await notifications.PublishAsync([committing]);
                return result;
            }
            catch (Exception error) when (committing is not null &&
                (BookingSqlFailures.IsUncertainCommit(error) || error is OperationCanceledException))
            {
                if (!await CommittedAsync(bookingId, correlation))
                    return Result<bool>.Fail(Unknown);
                await notifications.PublishAsync([committing]);
                return Result<bool>.Ok(true);
            }
            catch (Exception error) when (BookingSqlFailures.IsDatabaseFailure(error) && !ct.IsCancellationRequested)
            {
                if (!BookingSqlFailures.IsTransient(error) || retry == BookingSqlFailures.MaximumRetries)
                    return Result<bool>.Fail(Busy);
                await Task.Delay(BookingSqlFailures.Backoff(retry), ct);
            }
        }
    }

    private async Task<Result<bool>> AttemptAsync(int id, string correlation, Action<ScheduleChange> onCommit, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var location = await LocateAsync(db, id, ct);
        if (location is null)
            return Result<bool>.Ok(false);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockAsync(db, [ManagementStore.Resource("Branch", location.BranchId)], ct, shared: true);
        await LockAsync(db, [ManagementStore.Resource("Customer", location.CustomerId)], ct);
        await LockAsync(db, [ManagementStore.Resource("Court", location.CourtId)], ct);
        if (location.FixedScheduleId is int fixedId)
            await LockAsync(db, [ManagementStore.Resource("FixedSchedule", fixedId)], ct);
        await LockAsync(db, [ManagementStore.Resource("Booking", id)], ct);
        if (await LocateAsync(db, id, ct) != location)
            return Result<bool>.Fail(Busy);

        var booking = await db.Bookings.SingleAsync(x => x.Id == id, ct);
        var refundIds = await db.RefundRequests.AsNoTracking().Where(x => x.BookingId == id)
            .OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(ct);
        foreach (var refund in refundIds)
            await LockAsync(db, [ManagementStore.Resource("RefundRequest", refund)], ct);

        var now = LocalSecond(clock.Now);
        if (BookingMaintenanceRules.Due(booking.Status, booking.Channel, booking.BookingType, booking.StartTime,
            booking.EndTime, booking.DepositDeadlineAt, booking.HoldExpiresAt, booking.NoShowGraceMinutesSnapshot, now) is not { } kind)
            return Result<bool>.Ok(false);
        if (booking.CreatedAt > now || booking.DepositDeadlineAt < booking.CreatedAt ||
            booking.Channel == BookingChannel.Online && booking.PayRef is null && booking.DepositDeadlineAt != booking.HoldExpiresAt)
            return Result<bool>.Fail(BookingReversalRules.InvalidState);

        var (balance, paid) = await SqlBookingReversals.BookingBalanceAsync(db, booking, ct);
        var quote = BookingReversalRules.Terminate(kind, balance, paid, false);
        if (quote.Data is not { } amounts)
            return Result<bool>.Fail(quote.Error!);

        var expiry = kind == BookingTermination.DepositExpired;
        var previous = booking.Status;
        booking.Status = expiry ? BookingStatus.Cancelled : BookingStatus.NoShow;
        booking.UpdatedAt = now;
        if (expiry)
        {
            booking.CancelledAt = now;
            booking.CancelReason = "Tự động hủy do quá hạn cọc";
        }
        var refundRequest = amounts.NewRefund > 0 ? SqlBookingReversals.AddRefund(db, new(id, null), amounts.NewRefund,
            expiry ? "Hoàn tiền do hết hạn cọc" : "Hoàn phần thu vượt cọc do khách vắng mặt", null, now) : null;
        await db.SaveChangesAsync(ct);
        db.AuditLogs.Add(new AuditLog
        {
            Username = "Hệ thống", ActorRole = "System", ActorBranchId = location.BranchId,
            Action = expiry ? ExpiryAction : NoShowAction, EntityType = "Booking",
            EntityId = id.ToString(CultureInfo.InvariantCulture), Outcome = AuditOutcome.Succeeded,
            OldValues = JsonSerializer.Serialize(new { Status = previous.ToString() }),
            NewValues = JsonSerializer.Serialize(new { Status = booking.Status.ToString(), RefundId = refundRequest?.Id, amounts }),
            CreatedAt = now, CorrelationId = correlation
        });
        await db.SaveChangesAsync(ct);
        onCommit(new(location.BranchId, DateOnly.FromDateTime(booking.StartTime)));
        await tx.CommitAsync(ct);
        return Result<bool>.Ok(true);
    }

    private async Task<bool> CommittedAsync(int id, string correlation)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var ct = timeout.Token;
        var entityId = id.ToString(CultureInfo.InvariantCulture);
        try
        {
            await using var db = await store.OpenAsync(ct);
            return await db.AuditLogs.AsNoTracking().AnyAsync(x => x.CorrelationId == correlation && x.EntityId == entityId &&
                x.ActorRole == "System" && x.Outcome == AuditOutcome.Succeeded &&
                (x.Action == ExpiryAction || x.Action == NoShowAction), ct);
        }
        catch (Exception error) when (BookingSqlFailures.IsDatabaseFailure(error) || error is OperationCanceledException)
        {
            return false;
        }
    }

    private static Task<Location?> LocateAsync(AppDbContext db, int id, CancellationToken ct) =>
        (from booking in db.Bookings.AsNoTracking()
         join court in db.Courts.AsNoTracking() on booking.CourtId equals court.Id
         where booking.Id == id
         select new Location(court.BranchId, booking.CustomerId, court.Id, booking.FixedScheduleId)).SingleOrDefaultAsync(ct);

    private sealed record Location(int BranchId, int CustomerId, int CourtId, int? FixedScheduleId);
}

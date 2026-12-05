using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Bookings.BookingReads;

namespace AeroZone.Infrastructure.Bookings;

internal sealed partial class SqlBookingReversals
{
    private const int PageSize = 25;

    public async Task<Result<RefundPage>> ListAsync(RefundListFilter filter, CancellationToken ct)
    {
        if (filter.Page is < 1 or > int.MaxValue / PageSize || filter.Status is { } status && !Enum.IsDefined(status) ||
            filter.BranchId is <= 0 || filter.From > filter.Through || filter.Through == DateOnly.MaxValue)
            return Result<RefundPage>.Fail(Invalid);
        await using var db = await store.OpenAsync(ct);
        var actor = await ActorAsync(store, db, BookingChannel.Counter, LocalSecond(clock.Now), ct);
        if (actor is null || filter.BranchId is int branch && !InScope(actor, branch))
            return Result<RefundPage>.Fail(Forbidden);
        var rows = ScopedRefunds(db, actor);
        if (filter.BranchId is int branchId)
            rows = rows.Where(x => x.BranchId == branchId);
        if (filter.Status is { } requestedStatus)
            rows = rows.Where(x => x.Refund.Status == requestedStatus);
        if (filter.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue);
            rows = rows.Where(x => x.Refund.RequestedAt >= start);
        }
        if (filter.Through is { } through)
        {
            var end = through.AddDays(1).ToDateTime(TimeOnly.MinValue);
            rows = rows.Where(x => x.Refund.RequestedAt < end);
        }
        var total = await rows.CountAsync(ct);
        var page = await rows.OrderByDescending(x => x.Refund.RequestedAt).ThenByDescending(x => x.Refund.Id)
            .Skip((filter.Page - 1) * PageSize).Take(PageSize).ToArrayAsync(ct);
        return Result<RefundPage>.Ok(new(page.Select(Describe).ToArray(), total, filter.Page, PageSize,
            actor.Role is Role.Admin or Role.Manager));
    }

    public Task<Result<RefundDetails>> DetailAsync(int refundId, CancellationToken ct) =>
        refundId <= 0 ? FailAsync<RefundDetails>(Missing) :
        ReadAsync(new(new(null, null), refundId), BookingChannel.Counter, false, async (db, actor, _) =>
        {
            var match = await ScopedRefunds(db, actor).SingleOrDefaultAsync(x => x.Refund.Id == refundId, ct);
            return match is null ? Result<RefundDetails>.Fail(Missing) : Result<RefundDetails>.Ok(Describe(match));
        }, ct);

    private static IQueryable<ScopedRefund> ScopedRefunds(AppDbContext db, User actor) =>
        from refund in db.RefundRequests.AsNoTracking()
        join booking in db.Bookings.AsNoTracking() on refund.BookingId equals booking.Id into bookingRows
        from booking in bookingRows.DefaultIfEmpty()
        join court in db.Courts.AsNoTracking() on booking.CourtId equals court.Id into courtRows
        from court in courtRows.DefaultIfEmpty()
        join bank in db.BankTransactions.AsNoTracking() on refund.BankTransactionId equals bank.Id into bankRows
        from bank in bankRows.DefaultIfEmpty()
        let branch = refund.BookingId != null ? (int?)court.BranchId : bank.BranchId
        where actor.Role == Role.Admin || branch != null && branch == actor.BranchId
        select new ScopedRefund { Refund = refund, BranchId = branch, BookingCode = refund.BookingId == null ? null : booking.BookingCode };

    private static RefundDetails Describe(ScopedRefund row)
    {
        var refund = row.Refund;
        return new(refund.Id, new(refund.BookingId, refund.BankTransactionId), row.BranchId, row.BookingCode,
            refund.Amount, refund.Status, refund.RequestedAt, refund.RequestedAt.Date.AddDays(2), refund.ApprovedAt,
            refund.ResolvedAt, refund.SettledAt, refund.RefundMethod, refund.Reason, refund.ResolutionNote,
            Convert.ToBase64String(refund.RowVersion), Suffix(refund.ReferenceCode));
    }

    private sealed class ScopedRefund
    {
        public required RefundRequest Refund { get; init; }
        public int? BranchId { get; init; }
        public string? BookingCode { get; init; }
    }
}

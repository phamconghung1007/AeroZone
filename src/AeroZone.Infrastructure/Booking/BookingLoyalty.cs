using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AeroZone.Infrastructure.Bookings;

// Call inside the financial transaction under the shared tier configuration and exclusive Customer locks.
internal static class BookingLoyalty
{
    internal sealed record Plan(Customer Customer, MembershipTier CurrentTier, MembershipTier NextTier, int Delta, long ExistingBookingPoints)
    {
        internal SettlementSummary Summary(DateTime? completedAt) =>
            new(completedAt, Customer.TotalPoints, Customer.MembershipTierId, NextTier.Name);
    }

    internal static async Task<Result<Plan>> ReadAsync(AppDbContext db, Booking booking, BookingDepositPlan payment,
        bool initiallyCompleting, CancellationToken ct)
    {
        var customer = await db.Customers.SingleAsync(x => x.Id == booking.CustomerId, ct);
        var tiers = await db.MembershipTiers.AsNoTracking().OrderBy(x => x.MinPoints).ToArrayAsync(ct);
        var tier = tiers.SingleOrDefault(x => x.Id == customer.MembershipTierId);
        if (tier is null || !TierAdministration.ValidSet(tiers) || customer.IsWalkIn && tier.Id != tiers[0].Id)
            return Result<Plan>.Fail(BookingLoyaltyRules.InvalidLedger);

        var ledger = db.PointTransactions.Where(x => x.CustomerId == customer.Id || x.BookingId == booking.Id);
        if (await ledger.AnyAsync(x => x.CustomerId != customer.Id ||
            x.BookingId != null && !db.Bookings.Any(b => b.Id == x.BookingId && b.CustomerId == x.CustomerId), ct))
            return Result<Plan>.Fail(BookingLoyaltyRules.InvalidLedger);
        var totals = await ledger
            .GroupBy(_ => 1).Select(rows => new
            {
                Total = rows.Sum(x => (long)x.Points),
                NonBooking = rows.Sum(x => x.BookingId == null ? (long)x.Points : 0L),
                Booking = rows.Sum(x => x.BookingId == booking.Id ? (long)x.Points : 0L),
                BookingEntries = rows.LongCount(x => x.BookingId == booking.Id),
                Entries = rows.LongCount()
            }).SingleOrDefaultAsync(ct);
        if (booking.Status != BookingStatus.Completed && totals is { BookingEntries: > 0 } ||
            customer.IsWalkIn && totals is { Entries: > 0 })
            return Result<Plan>.Fail(BookingLoyaltyRules.InvalidLedger);

        var target = BookingLoyaltyRules.Target(payment.Status, customer.IsWalkIn, payment.Balance.PaidAmount, booking.FinalAmount);
        if (!target.IsSuccess)
            return Result<Plan>.Fail(target.Error);
        var delta = BookingLoyaltyRules.ApplyDelta(customer.TotalPoints, totals?.Total ?? 0, totals?.NonBooking ?? 0,
            totals?.Booking ?? 0, target.Data, customer.IsWalkIn);
        if (!delta.IsSuccess)
            return Result<Plan>.Fail(delta.Error);
        var selected = BookingLoyaltyRules.SelectTier(customer.TotalPoints + delta.Data, customer.MembershipTierId,
            tiers.Select(x => (x.Id, x.MinPoints)).ToArray());
        if (!selected.IsSuccess)
            return Result<Plan>.Fail(selected.Error);
        var next = initiallyCompleting || booking.Status == BookingStatus.Completed
            ? tiers.Single(x => x.Id == selected.Data) : tier;
        return Result<Plan>.Ok(new(customer, tier, next, delta.Data, totals?.Booking ?? 0));
    }

    internal static PointTransaction? Apply(AppDbContext db, Booking booking, Plan plan, int actorId, DateTime now,
        bool initial, string adjustmentKey, string reason)
    {
        plan.Customer.TotalPoints += plan.Delta;
        plan.Customer.MembershipTierId = plan.NextTier.Id;
        if (plan.Delta == 0)
            return null;
        var entry = new PointTransaction
        {
            BookingId = booking.Id, CustomerId = booking.CustomerId, CreatedByUserId = actorId, CreatedAt = now,
            Points = plan.Delta, Kind = initial ? PointTransactionKind.Award : PointTransactionKind.Adjustment,
            AdjustmentKey = adjustmentKey, Reason = reason
        };
        db.PointTransactions.Add(entry);
        return entry;
    }
}

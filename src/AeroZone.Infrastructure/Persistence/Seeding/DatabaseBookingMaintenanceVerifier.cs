using AeroZone.Application;
using AeroZone.Domain;
using AeroZone.Infrastructure.Bookings;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Persistence.Seeding.DatabaseSchemaVerifier;

namespace AeroZone.Infrastructure.Persistence.Seeding;

public sealed partial class DatabaseVerifier
{
    private static async Task VerifyBookingMaintenanceAsync(AppDbContext db, CancellationToken ct)
    {
        var events = db.AuditLogs.AsNoTracking().Where(x => x.Action == SqlBookingMaintenance.ExpiryAction ||
            x.Action == SqlBookingMaintenance.NoShowAction);
        Require(!await events.GroupBy(x => x.EntityId).AnyAsync(g => g.Count() > 1, ct), "A booking has duplicate maintenance audits.");
        Require(!await events.AnyAsync(audit => audit.ActorRole != "System" || audit.Username != "Hệ thống" ||
            audit.UserId != null || audit.Outcome != AuditOutcome.Succeeded || audit.EntityType != "Booking" || audit.ActorBranchId == null ||
            !db.Bookings.Any(b => b.Id.ToString() == audit.EntityId && db.Courts.Any(c => c.Id == b.CourtId && c.BranchId == audit.ActorBranchId)), ct),
            "Invalid System maintenance audit.");
        var transitions = await (from audit in events
                                 join booking in db.Bookings.AsNoTracking() on audit.EntityId equals booking.Id.ToString()
                                 select new { audit.Action, audit.CreatedAt, Booking = booking }).ToArrayAsync(ct);
        foreach (var row in transitions)
        {
            var booking = row.Booking;
            var expiry = row.Action == SqlBookingMaintenance.ExpiryAction;
            var termination = expiry ? BookingTermination.DepositExpired : BookingTermination.NoShow;
            Require(booking.Status == (expiry ? BookingStatus.Cancelled : BookingStatus.NoShow) &&
                (expiry ? booking.CancelledAt == row.CreatedAt : booking.CancelledAt is null) &&
                booking.CheckedInAt is null && booking.CompletedAt is null &&
                BookingMaintenanceRules.Due(expiry ? BookingStatus.Pending : BookingStatus.Confirmed, booking.Channel,
                    booking.BookingType, booking.StartTime, booking.EndTime, booking.DepositDeadlineAt, booking.HoldExpiresAt,
                    booking.NoShowGraceMinutesSnapshot, row.CreatedAt) == termination, "Invalid automatic booking transition.");
            var (balance, paid) = await SqlBookingReversals.BookingBalanceAsync(db, booking, ct);
            var state = BookingReversalRules.Terminate(termination, balance, paid, false);
            Require(state.Data?.NewRefund == 0 && !await db.PointTransactions.AsNoTracking().AnyAsync(x =>
                x.BookingId == booking.Id && x.Kind == PointTransactionKind.Award, ct), "Invalid automatic refund or award ledger.");
        }
    }
}

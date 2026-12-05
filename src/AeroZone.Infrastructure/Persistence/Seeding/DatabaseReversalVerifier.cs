using System.Globalization;
using System.Text.Json;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Persistence.Seeding.DatabaseSchemaVerifier;

namespace AeroZone.Infrastructure.Persistence.Seeding;

public sealed partial class DatabaseVerifier
{
    private static async Task VerifyReversalsAsync(AppDbContext db, CancellationToken ct)
    {
        var refunds = db.RefundRequests.AsNoTracking();
        var outgoing = db.Payments.AsNoTracking().Where(x => x.PaymentType == PaymentType.Refund);
        Require(!await refunds.AnyAsync(r => (r.BookingId == null) == (r.BankTransactionId == null) || r.Amount <= 0 ||
            r.Status != RefundStatus.Completed && (r.PaymentId != null || r.SettledAt != null) ||
            r.Status == RefundStatus.Completed && (r.SettledAt < r.ApprovedAt || r.SettledAt > r.ResolvedAt), ct),
            "A refund has an invalid source, amount or state.");
        Require(!await outgoing.AnyAsync(p => p.BankTransactionId != null ||
            !refunds.Any(r => r.Status == RefundStatus.Completed && r.PaymentId == p.Id && r.BookingId == p.BookingId &&
                r.Amount == p.Amount && r.RefundMethod == p.PaymentMethod && r.ReferenceCode == p.ReferenceCode &&
                r.SettledAt == p.PaymentTime && r.ResolvedByUserId == p.CreatedByUserId), ct) &&
            !await refunds.AnyAsync(r => r.Status == RefundStatus.Completed && r.BookingId != null &&
                !outgoing.Any(p => p.Id == r.PaymentId), ct), "A refund is not linked to its actual payout.");
        Require(!await db.Bookings.AnyAsync(b => b.PaidAmount < refunds
            .Where(r => r.BookingId == b.Id && (r.Status == RefundStatus.Pending || r.Status == RefundStatus.Approved))
            .Sum(r => r.Amount), ct), "Open booking refund obligations exceed actual paid money.");
        Require(!await db.BankTransactions.AnyAsync(b =>
            b.RefundedAmount != refunds.Where(r => r.BankTransactionId == b.Id && r.Status == RefundStatus.Completed).Sum(r => r.Amount) ||
            b.AppliedAmount + b.RefundedAmount + refunds.Where(r => r.BankTransactionId == b.Id &&
                (r.Status == RefundStatus.Approved || r.Status == RefundStatus.Pending)).Sum(r => r.Amount) > b.Amount ||
            (!b.IsIncoming || b.BranchId == null || b.BankBin == null) &&
                refunds.Any(r => r.BankTransactionId == b.Id && r.Status != RefundStatus.Rejected), ct),
            "A bank refund exceeds or contradicts the outside-ledger source.");

        var audits = await db.AuditLogs.AsNoTracking()
            .Where(x => x.Operation == "CancelBooking" || x.Operation == "RequestRefund" || x.Operation == "ApproveRefund" ||
                x.Operation == "RejectRefund" || x.Operation == "SettleRefund" ||
                x.Action == "Invoice.Print" && x.Outcome == AuditOutcome.Succeeded)
            .OrderBy(x => x.Id).ToArrayAsync(ct);
        var copyNumbers = new Dictionary<int, int>();
        foreach (var audit in audits)
        {
            ReversalReceipt? facts = null;
            try
            {
                if (audit.ResultJson is { Length: > 0 and <= 2048 } json)
                    facts = JsonSerializer.Deserialize<ReversalReceipt>(json);
            }
            catch (JsonException) { /* Only the invariant is reported. */ }
            Require(facts is not null && facts.Operation == audit.Operation && audit.Outcome == AuditOutcome.Succeeded &&
                audit.UserId is > 0 && audit.ActorKey == $"U:{audit.UserId.Value.ToString(CultureInfo.InvariantCulture)}" &&
                facts.RecordedAt == audit.CreatedAt && new RefundSource(facts.BookingId, facts.BankTransactionId).IsValid,
                "A reversal or print receipt is malformed.");
            var receipt = facts!;
            var entityId = receipt.Operation is "CancelBooking" or "PrintInvoice" ? receipt.BookingId : receipt.RefundId;
            Require(entityId is > 0 && entityId.Value.ToString(CultureInfo.InvariantCulture) == audit.EntityId,
                "A reversal or print receipt references the wrong entity.");
            if (receipt.Operation == "PrintInvoice")
            {
                var bookingId = receipt.BookingId!.Value;
                var expected = copyNumbers.GetValueOrDefault(bookingId) + 1;
                Require(audit.Action == "Invoice.Print" && receipt.PrintNumber == expected &&
                    receipt.PrintFormat is InvoiceFormat.A5 or InvoiceFormat.Thermal80 &&
                    await db.Bookings.AnyAsync(x => x.Id == bookingId, ct), "Invoice copy sequence is inconsistent.");
                copyNumbers[bookingId] = expected;
            }
            else if (receipt.RefundId is int refundId)
            {
                Require(await refunds.AnyAsync(x => x.Id == refundId && x.BookingId == receipt.BookingId &&
                    x.BankTransactionId == receipt.BankTransactionId && x.Amount == receipt.Amount &&
                    (receipt.Operation != "SettleRefund" || x.Status == RefundStatus.Completed &&
                        x.PaymentId == receipt.PaymentId && x.SettledAt == (receipt.ActualPaidAt ?? receipt.RecordedAt) &&
                        x.ResolvedAt == receipt.RecordedAt), ct),
                    "A refund receipt has no matching source or payout.");
                if (receipt.ReplacementId is int replacement)
                    Require(replacement != refundId && await refunds.AnyAsync(x => x.Id == replacement &&
                        x.BookingId == receipt.BookingId && x.BankTransactionId == receipt.BankTransactionId, ct),
                        "A correction has no matching replacement obligation.");
            }
            if (receipt.Operation == "CancelBooking")
                Require(receipt.PreviousBookingStatus is BookingStatus.Pending or BookingStatus.Confirmed &&
                    receipt.Cancellation?.NewRefund == receipt.Amount && (receipt.Amount > 0) == receipt.RefundId.HasValue &&
                    await db.Bookings.AnyAsync(x => x.Id == receipt.BookingId && x.Status == BookingStatus.Cancelled &&
                        x.CancelledAt == receipt.RecordedAt, ct), "A cancellation receipt differs from the committed booking.");
        }
    }
}

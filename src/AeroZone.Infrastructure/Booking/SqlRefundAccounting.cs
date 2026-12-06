using System.Globalization;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Application.BookingReversalRules;
using static AeroZone.Infrastructure.Bookings.BookingReads;

namespace AeroZone.Infrastructure.Bookings;

internal sealed partial class SqlBookingReversals
{
    private static readonly Error BankSourceInvalid = new("PAY_BANK_EVIDENCE", "Chưa xác minh được khoản tiền vào thuộc AeroZone.");
    private static readonly Error ReferenceUsed = new("PAY_REFERENCE_DUPLICATE", "Tham chiếu đã được dùng cho nguồn tiền này.");
    private static readonly Error InvalidPayoutTime = new("PAY_INVALID_TIME", "Giờ thực trả phải từ lúc duyệt đến thời điểm hiện tại.");

    public Task<Result<ReversalResult>> RequestRefundAsync(RefundRequestInput request, CancellationToken ct)
    {
        if (!BookingRequest.IsValidText(request.Reason))
            return FailAsync<ReversalResult>(Invalid);
        var reason = ManagementStore.Clean(request.Reason);
        var correction = NullIfEmpty(request.CorrectionReference?.Trim());
        if (!PositiveMoney(request.Amount) || !ManagementStore.ValidText(reason, 250) ||
            request.EvidenceVerified != (correction is not null) || correction is not null && !ValidReference(correction))
            return FailAsync<ReversalResult>(Invalid);
        return ExecuteAsync(new(request.Source, null), BookingChannel.Counter, RequestOperation, request.RequestKey,
            request.RowVersion, request.CorrelationId, new
            {
                request.Source, Amount = request.Amount.ToString("G29", CultureInfo.InvariantCulture), Reason = reason, Correction = correction
            }, async (db, actor, location, version, now) =>
            {
                var account = await ReadAccountAsync(db, location, ct);
                if (account.Data is not { } funds)
                    return Result<ReversalReceipt>.Fail(account.Error!);
                if (!ManagementStore.SameVersion(funds.Version, version))
                    return Result<ReversalReceipt>.Fail(Stale);
                var limit = funds.Booking is { } booking
                    ? DirectBookingLimit(actor.Role, booking.Status, funds.Balance!, await MandatoryShortfallAsync(db, booking, funds.Balance!, ct))
                    : funds.Available;
                if (request.Amount > limit)
                    return Result<ReversalReceipt>.Fail(Exceeds);
                if (funds.Booking?.Status == BookingStatus.Completed && correction is null)
                    return Result<ReversalReceipt>.Fail(new("PAY_ADJUSTMENT_EVIDENCE", "Cần đối chiếu chứng từ và nhập mã tham chiếu."));
                if (funds.Booking?.Status != BookingStatus.Completed && correction is not null)
                    return Result<ReversalReceipt>.Fail(Invalid);
                var refund = AddRefund(db, location.Source, request.Amount, reason, actor.Id, now);
                await db.SaveChangesAsync(ct);
                return Result<ReversalReceipt>.Ok(Facts(RequestOperation, refund, now));
            }, ct, correction is null ? null : new { EvidenceVerified = true });
    }

    public Task<Result<ReversalResult>> ProcessRefundAsync(RefundMutation request, CancellationToken ct)
    {
        if (!BookingRequest.IsValidText(request.Reason))
            return FailAsync<ReversalResult>(Invalid);
        var operation = request.Target switch
        {
            RefundStatus.Approved => ApproveOperation,
            RefundStatus.Rejected => RejectOperation,
            RefundStatus.Completed => SettleOperation,
            _ => null
        };
        var reason = ManagementStore.Clean(request.Reason);
        var payout = request.Payout is { } evidence ? evidence with
        {
            Reference = evidence.Reference?.Trim() ?? "",
            SenderBin = NullIfEmpty(evidence.SenderBin?.Trim()),
            SenderAccount = BookingLifecycleRequest.NormalizeAccountNumber(evidence.SenderAccount),
            ActualPaidAt = evidence.ActualPaidAt is { } actual
                ? new DateTimeOffset(actual.UtcTicks - actual.UtcTicks % TimeSpan.TicksPerSecond, TimeSpan.Zero)
                : null
        } : null;
        if (operation is null || operation != ApproveOperation && !ManagementStore.ValidText(reason, 500) ||
            operation == ApproveOperation && reason.Length != 0 ||
            (operation == RejectOperation ? request.Rejection is null || !Enum.IsDefined(request.Rejection.Value) : request.Rejection is not null) ||
            (operation == SettleOperation ? !ValidPayout(payout) : payout is not null))
            return FailAsync<ReversalResult>(Invalid);

        return ExecuteAsync(new(new(null, null), request.RefundId), BookingChannel.Counter, operation, request.RequestKey,
            request.RowVersion, request.CorrelationId, new { request.RefundId, request.Target, Reason = reason, Payout = payout, request.Rejection },
            async (db, actor, location, version, now) =>
            {
                var refund = await db.RefundRequests.SingleAsync(x => x.Id == request.RefundId, ct);
                if (!ManagementStore.SameVersion(refund.RowVersion, version))
                    return Result<ReversalReceipt>.Fail(Stale);
                if (!CanMoveRefund(refund.Status, request.Target) || now < (refund.ApprovedAt ?? refund.RequestedAt))
                    return Result<ReversalReceipt>.Fail(InvalidState);
                var account = await ReadAccountAsync(db, location, ct);
                if (account.Data is not { } funds)
                    return Result<ReversalReceipt>.Fail(account.Error!);
                if (!PositiveMoney(refund.Amount) || refund.Amount > funds.Reserved)
                    return Result<ReversalReceipt>.Fail(BookingLifecycleRules.InvalidLedger);

                if (operation == SettleOperation)
                    return await SettleAsync(db, actor, location, funds, refund, payout!, reason, now, ct);

                RefundRequest? replacement = null;
                refund.Status = request.Target;
                if (operation == ApproveOperation)
                {
                    refund.ApprovedAt = now;
                    refund.ApprovedByUserId = actor.Id;
                }
                else
                {
                    refund.ResolvedAt = now;
                    refund.ResolvedByUserId = actor.Id;
                    refund.ResolutionNote = reason;
                    if (funds.Booking is { } booking && funds.Balance is { } balance)
                    {
                        var shortfall = await MandatoryShortfallAsync(db, booking,
                            balance with { ReservedRefund = balance.ReservedRefund - refund.Amount }, ct);
                        if (shortfall > 0)
                            replacement = AddRefund(db, location.Source, shortfall, "Thay thế nghĩa vụ hoàn theo chính sách", actor.Id, now);
                    }
                }
                await db.SaveChangesAsync(ct);
                return Result<ReversalReceipt>.Ok(Facts(operation, refund, now) with { ReplacementId = replacement?.Id });
            }, ct, operation switch
            {
                RejectOperation => new { ReasonCode = request.Rejection.ToString() },
                SettleOperation => new { OperatorConfirmedExternalPayout = true, Method = payout!.Method.ToString() },
                _ => null
            });
    }

    private static async Task<Result<ReversalReceipt>> SettleAsync(AppDbContext db, User actor, Location location, RefundAccount funds,
        RefundRequest refund, PayoutEvidence evidence, string reason, DateTime now, CancellationToken ct)
    {
        var paidAt = now;
        if (evidence.ActualPaidAt is { } actual)
        {
            if (actual.UtcTicks > DateTime.MaxValue.Ticks - TimeSpan.FromHours(7).Ticks)
                return Result<ReversalReceipt>.Fail(InvalidPayoutTime);
            paidAt = LocalSecond(actual);
        }
        if (refund.ApprovedAt is not { } approvedAt || paidAt < approvedAt || paidAt > now)
            return Result<ReversalReceipt>.Fail(InvalidPayoutTime);

        var sameSource = RefundsFor(db, location.Source);
        if (await sameSource.AnyAsync(x => x.Status == RefundStatus.Completed && x.ReferenceCode == evidence.Reference, ct))
            return Result<ReversalReceipt>.Fail(ReferenceUsed);
        if (evidence.Method == PaymentMethod.BankTransfer && (location.BranchId is not int branch ||
            !await BranchManagement.OwnsReceivingAccountAsync(db, branch, evidence.SenderBin!, evidence.SenderAccount!, ct)))
            return Result<ReversalReceipt>.Fail(BankSourceInvalid);

        int? pointDelta = null;
        if (funds.Booking is { } booking)
        {
            var balance = funds.Balance!;
            var newPaid = balance.PaidAmount - refund.Amount;
            BookingLoyalty.Plan? points = null;
            if (booking.Status == BookingStatus.Completed)
            {
                var newBalance = balance with { PaidAmount = newPaid, ReservedRefund = balance.ReservedRefund - refund.Amount };
                var result = await BookingLoyalty.ReadAsync(db, booking, new(booking.Status, newBalance), false, ct);
                if (result.Data is not { } plan)
                    return Result<ReversalReceipt>.Fail(result.Error!);
                var oldTarget = BookingLoyaltyRules.Target(booking.Status, plan.Customer.IsWalkIn, balance.PaidAmount, booking.FinalAmount);
                if (!oldTarget.IsSuccess || oldTarget.Data != plan.ExistingBookingPoints)
                    return Result<ReversalReceipt>.Fail(BookingLoyaltyRules.InvalidLedger);
                points = plan;
            }

            var payment = new Payment
            {
                BookingId = booking.Id, Amount = refund.Amount, PaymentType = PaymentType.Refund, PaymentMethod = evidence.Method,
                PaymentTime = paidAt, CreatedByUserId = actor.Id, ReferenceCode = evidence.Reference,
                BankBinSnapshot = evidence.SenderBin, BankAccountNumberSnapshot = evidence.SenderAccount
            };
            db.Payments.Add(payment);
            booking.PaidAmount = newPaid;
            booking.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            refund.PaymentId = payment.Id;
            if (points is not null)
            {
                BookingLoyalty.Apply(db, booking, points, actor.Id, now, false,
                    $"RefundPayment:{payment.Id.ToString(CultureInfo.InvariantCulture)}", "Điều chỉnh điểm sau hoàn tiền");
                pointDelta = points.Delta;
            }
        }
        else
        {
            funds.Bank!.RefundedAmount += refund.Amount;
        }

        refund.Status = RefundStatus.Completed;
        refund.RefundMethod = evidence.Method;
        refund.ReferenceCode = evidence.Reference;
        refund.SettledAt = paidAt;
        refund.ResolvedAt = now;
        refund.ResolvedByUserId = actor.Id;
        refund.ResolutionNote = reason;
        await db.SaveChangesAsync(ct);
        return Result<ReversalReceipt>.Ok(Facts(SettleOperation, refund, now) with { PointDelta = pointDelta, ActualPaidAt = paidAt });
    }

    private static async Task<Result<RefundAccount>> ReadAccountAsync(AppDbContext db, Location location, CancellationToken ct)
    {
        var source = location.Source;
        if (source.BookingId is int id)
        {
            var booking = await db.Bookings.SingleAsync(x => x.Id == id, ct);
            var (balance, paid) = await BookingBalanceAsync(db, booking, ct);
            return ValidBalance(balance, paid)
                ? Result<RefundAccount>.Ok(new(booking, null, balance, balance.ReservedRefund, balance.NetPaid, booking.RowVersion))
                : Result<RefundAccount>.Fail(BookingLifecycleRules.InvalidLedger);
        }
        var bank = await db.BankTransactions.SingleAsync(x => x.Id == source.BankTransactionId, ct);
        if (!bank.IsIncoming || bank.BranchId is not int branch || bank.BankBin is not { } bin ||
            bank.Status == BankTxnStatus.Ignored ||
            !await BranchManagement.OwnsReceivingAccountAsync(db, branch, bin, bank.AccountNumber, ct))
            return Result<RefundAccount>.Fail(BankSourceInvalid);
        var refunds = RefundsFor(db, source);
        var reserved = await OpenRefunds(refunds).SumAsync(x => x.Amount, ct);
        var settled = await refunds.Where(x => x.Status == RefundStatus.Completed).SumAsync(x => x.Amount, ct);
        var linked = await db.Payments.Where(x => x.BankTransactionId == bank.Id || x.Id == bank.ManualPaymentId)
            .Select(x => new { x.Amount, x.BookingId, x.PaymentType, x.PaymentMethod, x.BankTransactionId,
                x.ReferenceCode, x.BankBinSnapshot, x.BankAccountNumberSnapshot })
            .ToArrayAsync(ct);
        if (settled != bank.RefundedAmount || linked.Length > 1 ||
            linked.Any(x => x.BookingId != bank.BookingId || x.PaymentType == PaymentType.Refund ||
                x.PaymentMethod != PaymentMethod.BankTransfer || x.BankBinSnapshot != bank.BankBin ||
                x.BankAccountNumberSnapshot != bank.AccountNumber ||
                bank.ManualPaymentId != null && (x.BankTransactionId != null || x.Amount != bank.Amount ||
                    x.ReferenceCode is null || !string.Equals(x.ReferenceCode, bank.ReferenceCode, StringComparison.Ordinal))) ||
            linked.Sum(x => x.Amount) != bank.AppliedAmount ||
            bank.BookingId is int linkedBooking && !await db.Bookings.AnyAsync(booking => booking.Id == linkedBooking &&
                db.Courts.Any(court => court.Id == booking.CourtId && court.BranchId == branch), ct) ||
            OutsideBalance(bank.Amount, bank.AppliedAmount, bank.RefundedAmount, reserved) is not { } available)
            return Result<RefundAccount>.Fail(BookingLifecycleRules.InvalidLedger);
        return Result<RefundAccount>.Ok(new(null, bank, null, reserved, available, bank.RowVersion));
    }

    internal static async Task<(BookingDepositBalance Balance, decimal Paid)> BookingBalanceAsync(AppDbContext db, Booking booking,
        CancellationToken ct)
    {
        var payments = db.Payments.AsNoTracking().Where(x => x.BookingId == booking.Id);
        var refunds = RefundsFor(db, new(booking.Id, null));
        var reserved = await OpenRefunds(refunds).SumAsync(x => x.Amount, ct);
        var completed = refunds.Where(x => x.Status == RefundStatus.Completed);
        var refundPayments = payments.Where(x => x.PaymentType == PaymentType.Refund);
        var inconsistent = await refundPayments.AnyAsync(p => !completed.Any(r => r.PaymentId == p.Id && r.Amount == p.Amount &&
            r.RefundMethod == p.PaymentMethod && r.ReferenceCode == p.ReferenceCode && r.SettledAt == p.PaymentTime &&
            r.ResolvedByUserId == p.CreatedByUserId), ct) ||
            await completed.AnyAsync(r => !refundPayments.Any(p => p.Id == r.PaymentId), ct);
        var paid = inconsistent ? -1 : await payments.SumAsync(x => x.PaymentType == PaymentType.Refund ? -x.Amount : x.Amount, ct);
        return (new(booking.FinalAmount, booking.DepositAmount, booking.PaidAmount, reserved), paid);
    }

    private static async Task<decimal> MandatoryShortfallAsync(AppDbContext db, Booking booking, BookingDepositBalance balance,
        CancellationToken ct)
    {
        // Online hard expiry can precede Start. The worker's atomic System audit distinguishes it from voluntary cancellation.
        var entityId = booking.Id.ToString(CultureInfo.InvariantCulture);
        var earlyExpiry = booking.Status == BookingStatus.Cancelled && booking.Channel == BookingChannel.Online &&
            booking.CancelledAt < booking.StartTime && await db.AuditLogs.AnyAsync(x => x.EntityType == "Booking" &&
                x.EntityId == entityId && x.Action == SqlBookingMaintenance.ExpiryAction && x.ActorRole == "System" &&
                x.UserId == null && x.CreatedAt == booking.CancelledAt && x.Outcome == AuditOutcome.Succeeded, ct);
        var termination = booking.Status switch
        {
            BookingStatus.Cancelled when earlyExpiry => BookingTermination.DepositExpired,
            BookingStatus.Cancelled when booking.CancelledAt < booking.StartTime => BookingTermination.Voluntary,
            BookingStatus.Cancelled when booking.CancelledAt >= booking.StartTime => BookingTermination.DepositExpired,
            BookingStatus.NoShow => BookingTermination.NoShow,
            _ => (BookingTermination?)null
        };
        if (termination is not { } kind)
            return 0;
        return Terminate(kind, balance, balance.PaidAmount,
            booking.CancelledAt <= CancellationDeadline(booking)).Data?.NewRefund ?? 0;
    }

    private static IQueryable<RefundRequest> RefundsFor(AppDbContext db, RefundSource source) =>
        source.BookingId is int bookingId ? db.RefundRequests.Where(x => x.BookingId == bookingId)
            : db.RefundRequests.Where(x => x.BankTransactionId == source.BankTransactionId);

    private static IQueryable<RefundRequest> OpenRefunds(IQueryable<RefundRequest> rows) =>
        rows.Where(x => x.Status == RefundStatus.Pending || x.Status == RefundStatus.Approved);

    internal static RefundRequest AddRefund(AppDbContext db, RefundSource source, decimal amount, string reason, int? actorId, DateTime now)
    {
        var refund = new RefundRequest
        {
            BookingId = source.BookingId, BankTransactionId = source.BankTransactionId, Amount = amount,
            Reason = reason, Status = RefundStatus.Pending, RequestedAt = now, RequestedByUserId = actorId
        };
        db.RefundRequests.Add(refund);
        return refund;
    }

    private static ReversalReceipt Facts(string operation, RefundRequest refund, DateTime now) =>
        new(operation, refund.BookingId, refund.BankTransactionId, refund.Id, refund.PaymentId, refund.Status, refund.Amount, now);

    private static bool ValidPayout(PayoutEvidence? payout) =>
        payout is { ConfirmedPaid: true } && ValidReference(payout.Reference) && payout.Method switch
        {
            PaymentMethod.Cash => payout.SenderBin is null && payout.SenderAccount is null,
            PaymentMethod.BankTransfer => payout.SenderBin is { Length: 6 } bin && bin.All(char.IsAsciiDigit) &&
                payout.SenderAccount is { Length: > 0 and <= 30 } account && account.All(char.IsAsciiDigit),
            _ => false
        };

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
    private static bool ValidReference(string value) => value.Length is > 0 and <= 100 && value.All(c => c is >= ' ' and <= '~');

    private sealed record RefundAccount(Booking? Booking, BankTransaction? Bank, BookingDepositBalance? Balance,
        decimal Reserved, decimal Available, byte[] Version);
}

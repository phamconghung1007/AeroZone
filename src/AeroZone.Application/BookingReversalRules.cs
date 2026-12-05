using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application;

public enum BookingTermination { Voluntary = 1, DepositExpired, NoShow }

public sealed record CancellationAmounts(decimal Paid, decimal Reserved, decimal PolicyRetention, decimal NewRefund)
{
    public decimal RemainingAfterObligations => Paid - Reserved - NewRefund;
}

public static class BookingReversalRules
{
    public static readonly Error InvalidState = new("BKG_INVALID_STATE", "Trạng thái hoặc thời điểm không cho phép thao tác.");
    public static readonly Error Exceeds = new("PAY_EXCEEDS", "Số tiền vượt quá khoản có thể hoàn.");

    public static bool ValidBalance(BookingDepositBalance balance, decimal ledgerPaid) =>
        BookingLifecycleRules.IsMoney(balance.FinalAmount) && BookingLifecycleRules.IsMoney(balance.DepositAmount) &&
        balance.DepositAmount <= balance.FinalAmount && BookingLifecycleRules.IsMoney(balance.PaidAmount) &&
        balance.PaidAmount == ledgerPaid && BookingLifecycleRules.IsMoney(balance.ReservedRefund) &&
        balance.ReservedRefund <= balance.PaidAmount;

    public static Result<CancellationAmounts> Terminate(BookingTermination termination, BookingDepositBalance balance,
        decimal ledgerPaid, bool beforeFreeCancellationDeadline)
    {
        if (!Enum.IsDefined(termination) || !ValidBalance(balance, ledgerPaid))
            return Result<CancellationAmounts>.Fail(BookingLifecycleRules.InvalidLedger);
        var retainDeposit = termination == BookingTermination.NoShow ||
                            termination == BookingTermination.Voluntary && !beforeFreeCancellationDeadline;
        var retained = retainDeposit ? Math.Min(balance.PaidAmount, balance.DepositAmount) : 0;
        return Result<CancellationAmounts>.Ok(new(balance.PaidAmount, balance.ReservedRefund, retained,
            Math.Max(0, balance.PaidAmount - retained - balance.ReservedRefund)));
    }

    public static bool CanCancel(BookingStatus status, DateTime start, DateTime now) =>
        status is BookingStatus.Pending or BookingStatus.Confirmed && now < start;

    public static decimal DirectBookingLimit(Role role, BookingStatus status, BookingDepositBalance balance,
        decimal mandatoryShortfall = 0)
    {
        if (role is not (Role.Staff or Role.Manager or Role.Admin))
            return 0;
        var available = balance.PaidAmount - balance.ReservedRefund;
        return status switch
        {
            BookingStatus.Pending or BookingStatus.Confirmed or BookingStatus.CheckedIn => Math.Max(0, available - balance.FinalAmount),
            BookingStatus.Cancelled or BookingStatus.NoShow => role == Role.Staff
                ? Math.Clamp(mandatoryShortfall, 0, available) : available,
            BookingStatus.Completed when role is Role.Manager or Role.Admin => available,
            _ => 0
        };
    }

    public static bool CanMoveRefund(RefundStatus from, RefundStatus to) => (from, to) switch
    {
        (RefundStatus.Pending, RefundStatus.Approved or RefundStatus.Rejected) => true,
        (RefundStatus.Approved, RefundStatus.Completed or RefundStatus.Rejected) => true,
        _ => false
    };

    public static bool PositiveMoney(decimal amount) => amount > 0 && BookingLifecycleRules.IsMoney(amount);

    public static decimal? OutsideBalance(decimal amount, decimal applied, decimal refunded, decimal reserved) =>
        PositiveMoney(amount) && BookingLifecycleRules.IsMoney(applied) && BookingLifecycleRules.IsMoney(refunded) &&
        BookingLifecycleRules.IsMoney(reserved) && applied + refunded + reserved <= amount
            ? amount - applied - refunded - reserved : null;
}

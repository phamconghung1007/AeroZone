using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application;

public enum BookingLifecycleOperation
{
    RecordDeposit = 1,
    Cancel,
    ExpirePending,
    Reschedule,
    CheckIn,
    MarkNoShow,
    Complete,
    AdjustCompleted
}

public sealed record BookingDepositBalance(decimal FinalAmount, decimal DepositAmount, decimal PaidAmount, decimal ReservedRefund)
{
    public decimal NetPaid => PaidAmount - ReservedRefund;
    public decimal RemainingDeposit => Math.Max(0, DepositAmount - NetPaid);
    public decimal RemainingSettlement => Math.Max(0, FinalAmount - NetPaid);
    public decimal MaximumCollectible => Math.Max(0, FinalAmount - PaidAmount);
}

public sealed record BookingDepositPlan(BookingStatus Status, BookingDepositBalance Balance);

public static class BookingLifecycleRules
{
    private const decimal MaximumMoney = 999_999_999_999_999_999m;
    private static readonly Error InvalidState = new("BKG_INVALID_STATE", "Trạng thái hiện tại không cho phép thao tác này.");
    public static readonly Error InvalidLedger = new("PAY_LEDGER_INCONSISTENT", "Chưa thể xác nhận số dư đã ghi. Vui lòng kiểm tra sổ thu.");

    /// <summary>Checks the operation-specific state edge after its separate eligibility rules are satisfied.</summary>
    public static Result<BookingStatus> Transition(BookingLifecycleOperation operation, BookingType type,
        BookingStatus source, BookingStatus target)
    {
        var allowed = Enum.IsDefined(type) && (operation, source, target) switch
        {
            (BookingLifecycleOperation.RecordDeposit, BookingStatus.Pending, BookingStatus.Pending or BookingStatus.Confirmed) => true,
            (BookingLifecycleOperation.Cancel, BookingStatus.Pending or BookingStatus.Confirmed, BookingStatus.Cancelled) => true,
            (BookingLifecycleOperation.ExpirePending, BookingStatus.Pending, BookingStatus.Cancelled) => true,
            (BookingLifecycleOperation.Reschedule, BookingStatus.Pending or BookingStatus.Confirmed,
                BookingStatus.Pending or BookingStatus.Confirmed) => type == BookingType.Single,
            (BookingLifecycleOperation.CheckIn, BookingStatus.Confirmed, BookingStatus.CheckedIn) => true,
            (BookingLifecycleOperation.MarkNoShow, BookingStatus.Confirmed, BookingStatus.NoShow) => true,
            (BookingLifecycleOperation.Complete, BookingStatus.CheckedIn, BookingStatus.Completed) => true,
            (BookingLifecycleOperation.AdjustCompleted, BookingStatus.Completed, BookingStatus.Completed) => true,
            _ => false
        };

        return allowed ? Result<BookingStatus>.Ok(target) : Result<BookingStatus>.Fail(InvalidState);
    }

    public static Result<BookingDepositPlan> PlanDeposit(BookingType type, BookingStatus status, BookingDepositBalance balance,
        decimal ledgerPaid, decimal amount, PaymentMethod method)
    {
        if (ValidateDepositInput(amount, method) is { } invalid)
            return Result<BookingDepositPlan>.Fail(invalid);

        var state = Transition(BookingLifecycleOperation.RecordDeposit, type, status, BookingStatus.Pending);
        if (!state.IsSuccess)
            return Result<BookingDepositPlan>.Fail(state.Error);
        if (!IsMoney(balance.FinalAmount) || !IsMoney(balance.DepositAmount) || balance.DepositAmount > balance.FinalAmount ||
            balance.DepositAmount == 0 || !IsMoney(balance.PaidAmount) || balance.PaidAmount != ledgerPaid ||
            !IsMoney(balance.ReservedRefund) || balance.ReservedRefund > balance.PaidAmount)
            return Result<BookingDepositPlan>.Fail(InvalidLedger);
        if (amount > balance.MaximumCollectible)
            return Result<BookingDepositPlan>.Fail(new("PAY_EXCEEDS", "Số tiền vượt quá số còn phải thu.", "amount"));

        var updated = balance with { PaidAmount = balance.PaidAmount + amount };
        var target = updated.NetPaid >= updated.DepositAmount ? BookingStatus.Confirmed : BookingStatus.Pending;
        return Result<BookingDepositPlan>.Ok(new(target, updated));
    }

    public static Error? ValidateDepositInput(decimal amount, PaymentMethod method)
    {
        if (!IsMoney(amount) || amount == 0)
            return new("VAL_FORMAT", "Số tiền phải là số nguyên VND dương hợp lệ.", "amount");
        return method is PaymentMethod.Cash or PaymentMethod.BankTransfer
            ? null
            : new("VAL_FORMAT", "Phương thức ghi nhận không hợp lệ.", "paymentMethod");
    }

    public static Result<BookingDepositPlan> PlanSettlement(BookingType type, BookingStatus status,
        BookingDepositBalance balance, decimal ledgerPaid, decimal amount, SettlementOperation operation)
    {
        var adjustment = operation == SettlementOperation.AdjustCompletedPayment;
        if (!Enum.IsDefined(operation) || !IsMoney(amount) || adjustment && amount == 0)
            return Result<BookingDepositPlan>.Fail(new("VAL_FORMAT", "Số tiền VND không hợp lệ.", "amount"));
        var state = Transition(adjustment ? BookingLifecycleOperation.AdjustCompleted : BookingLifecycleOperation.Complete,
            type, status, BookingStatus.Completed);
        if (!state.IsSuccess)
            return Result<BookingDepositPlan>.Fail(state.Error);
        if (!IsMoney(balance.FinalAmount) || !IsMoney(balance.DepositAmount) || balance.DepositAmount > balance.FinalAmount ||
            !IsMoney(balance.PaidAmount) || balance.PaidAmount != ledgerPaid ||
            !IsMoney(balance.ReservedRefund) || balance.ReservedRefund > balance.PaidAmount)
            return Result<BookingDepositPlan>.Fail(InvalidLedger);
        if (amount > balance.MaximumCollectible)
            return Result<BookingDepositPlan>.Fail(new("PAY_EXCEEDS", "Số tiền vượt quá số còn phải thu.", "amount"));
        var updated = balance with { PaidAmount = balance.PaidAmount + amount };
        if (!adjustment && updated.NetPaid < updated.FinalAmount && amount == 0)
            return Result<BookingDepositPlan>.Fail(new("PAY_INVALID_STATE",
                "Số dư ròng chưa đủ để hoàn tất. Hãy kiểm tra nghĩa vụ hoàn tiền và số tiền còn được thu."));
        var target = adjustment || updated.NetPaid >= updated.FinalAmount ? BookingStatus.Completed : BookingStatus.CheckedIn;
        return Result<BookingDepositPlan>.Ok(new(target, updated));
    }

    public static Error? CheckDepositDeadline(BookingChannel channel, DateTime createdAt, DateTime start,
        DateTime? depositDeadline, DateTime? holdExpires, DateTimeOffset instant, bool hasPayRef = false)
    {
        if (!BookingTimeRules.TryLocalSecond(instant, out var now) || !IsLocalSecond(createdAt) ||
            !IsLocalSecond(start) || createdAt > start || now < createdAt)
            return InvalidState;

        switch (channel)
        {
            case BookingChannel.Counter or BookingChannel.System when depositDeadline is null && holdExpires is null:
                if (now < start)
                    return null;
                break;
            case BookingChannel.Online when depositDeadline is { } deadline && holdExpires is { } hold &&
                                            IsLocalSecond(deadline) && IsLocalSecond(hold) &&
                                            createdAt <= deadline && deadline <= hold && hold <= start &&
                                            (hasPayRef || deadline == hold):
                if (now <= deadline && now < hold)
                    return null;
                break;
            default:
                return InvalidState;
        }

        return new("PAY_INVALID_STATE", "Đơn đã hết hạn ghi nhận tiền cọc.");
    }

    public static Result<DateTime> PlanCheckIn(BookingType type, BookingStatus status, DateTime start, DateTime end,
        int graceMinutesSnapshot, DateTimeOffset instant)
    {
        var state = Transition(BookingLifecycleOperation.CheckIn, type, status, BookingStatus.CheckedIn);
        if (!state.IsSuccess)
            return Result<DateTime>.Fail(state.Error);
        if (!BookingTimeRules.TryLocalSecond(instant, out var now) || !IsLocalSecond(start) || !IsLocalSecond(end) ||
            start >= end || !SystemSettingRules.NoShowGrace.Accepts(graceMinutesSnapshot))
            return Result<DateTime>.Fail(InvalidState);

        var elapsed = now - start;
        if (elapsed < TimeSpan.FromMinutes(-30) || now >= end || elapsed > TimeSpan.FromMinutes(graceMinutesSnapshot))
            return Result<DateTime>.Fail(new("BKG_INVALID_STATE", "Đơn đang ngoài khung giờ check-in."));

        return Result<DateTime>.Ok(now);
    }

    internal static bool IsMoney(decimal value) => value is >= 0 and <= MaximumMoney && decimal.Truncate(value) == value;

    private static bool IsLocalSecond(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified && value.Ticks % TimeSpan.TicksPerSecond == 0;
}

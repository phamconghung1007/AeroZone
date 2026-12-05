using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public sealed record BookingMutation(int BookingId, string RowVersion, string RequestKey, Guid CorrelationId);

public sealed record DepositEvidence(bool OperatorVerified, string? BankBin, string? AccountNumber, string? ReferenceCode,
    DateTimeOffset? ActualReceivedAt, string? BackdateReason)
{
    public override string ToString() => nameof(DepositEvidence);
}

public sealed record RecordedDeposit(int Id, decimal Amount, PaymentMethod Method, DateTime ReceivedAt);

public enum SettlementOperation { CompleteBooking = 1, AdjustCompletedPayment }

public sealed record BookingSettlement(BookingMutation Mutation, decimal Amount, PaymentMethod? Method = null,
    DepositEvidence? Evidence = null, string? Reason = null);

public sealed record SettlementFacts(SettlementOperation Operation, bool CompletedByRequest, DateTime? CompletionTime,
    int? PointTransactionId, int PointDelta, int? PreviousTierId, int? AwardedTierId);

public sealed record SettlementSummary(DateTime? CompletedAt, int TotalPoints, int MembershipTierId, string MembershipTier);

public sealed record BookingLifecycleResult(int BookingId, string BookingCode, BookingStatus Status, string RowVersion,
    BookingDepositBalance Balance, DateTime? CheckedInAt, RecordedDeposit? Payment, bool IsReplay,
    SettlementFacts? Settlement = null, SettlementSummary? Loyalty = null);

public interface IBookingLifecycleService
{
    Task<Result<BookingLifecycleResult>> RecordDepositAsync(BookingMutation request, decimal amount, PaymentMethod method, CancellationToken ct,
        DepositEvidence? evidence = null);
    Task<Result<BookingLifecycleResult>> CheckInAsync(BookingMutation request, CancellationToken ct);
    Task<Result<BookingLifecycleResult>> RecoverDepositAsync(int bookingId, string requestKey, CancellationToken ct);
    Task<Result<BookingLifecycleResult>> SettleAsync(BookingSettlement request, SettlementOperation operation, CancellationToken ct);
    Task<Result<BookingLifecycleResult>> RecoverSettlementAsync(int bookingId, string requestKey, SettlementOperation operation,
        CancellationToken ct);
}

using System.Text.Json.Serialization;
using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public sealed record RefundSource(int? BookingId, long? BankTransactionId)
{
    public bool IsValid => BookingId is > 0 && BankTransactionId is null || BookingId is null && BankTransactionId is > 0;
}

public sealed record CancellationPreview(int BookingId, string BookingCode, string RowVersion, BookingStatus Status,
    DateTime Start, DateTime FreeUntil, DateTime AsOf, bool Eligible, CancellationAmounts Amounts, int BranchId,
    DateTime? CancelledAt, string? CancelReason);

public sealed record RefundRequestInput(RefundSource Source, decimal Amount, string Reason, string RowVersion,
    string RequestKey, Guid CorrelationId, string? CorrectionReference = null, bool EvidenceVerified = false)
{
    public override string ToString() => nameof(RefundRequestInput);
}

public sealed record RefundMutation(int RefundId, RefundStatus Target, string RowVersion, string RequestKey,
    Guid CorrelationId, string? Reason = null, PayoutEvidence? Payout = null, RefundRejection? Rejection = null);

public enum RefundRejection { Erroneous = 1, Duplicate }

public sealed record PayoutEvidence(PaymentMethod Method, string Reference, bool ConfirmedPaid, string? SenderBin,
    string? SenderAccount, DateTimeOffset? ActualPaidAt = null)
{
    public override string ToString() => nameof(PayoutEvidence);
}

public sealed record ReversalReceipt(string Operation, int? BookingId,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] long? BankTransactionId, int? RefundId,
    int? PaymentId, RefundStatus? RefundStatus, decimal Amount, DateTime RecordedAt, int? ReplacementId = null,
    int? PointDelta = null, int? PrintNumber = null, InvoiceFormat? PrintFormat = null,
    BookingStatus? PreviousBookingStatus = null, CancellationAmounts? Cancellation = null,
    string? PrintRowVersion = null, string? PrintReserved = null, DateTime? ActualPaidAt = null);

public sealed record ReversalResult(ReversalReceipt Receipt, bool IsReplay);

public sealed record RefundListFilter(RefundStatus? Status, int? BranchId, DateOnly? From, DateOnly? Through, int Page = 1);

public sealed record RefundDetails(int Id, RefundSource Source, int? BranchId, string? BookingCode, decimal Amount,
    RefundStatus Status, DateTime RequestedAt, DateTime DueAt, DateTime? ApprovedAt, DateTime? ResolvedAt,
    DateTime? SettledAt, PaymentMethod? Method, string Reason, string? ResolutionNote, string RowVersion, string? ReferenceSuffix);

public sealed record RefundPage(IReadOnlyList<RefundDetails> Rows, int Total, int Page, int PageSize, bool CanProcess);

public interface IBookingReversalService
{
    Task<Result<CancellationPreview>> PreviewAsync(int bookingId, BookingChannel channel, CancellationToken ct);
    Task<Result<ReversalResult>> CancelAsync(BookingMutation request, BookingChannel channel, string? reason, CancellationToken ct,
        CancellationAmounts? confirmedAmounts = null);
    Task<Result<ReversalResult>> RequestRefundAsync(RefundRequestInput request, CancellationToken ct);
    Task<Result<ReversalResult>> ProcessRefundAsync(RefundMutation request, CancellationToken ct);
    Task<Result<ReversalResult>> RecoverAsync(string operation, int? bookingId, long? bankTransactionId, int? refundId,
        BookingChannel channel, string key, CancellationToken ct);
    Task<Result<RefundPage>> ListAsync(RefundListFilter filter, CancellationToken ct);
    Task<Result<RefundDetails>> DetailAsync(int refundId, CancellationToken ct);
}

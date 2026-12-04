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

public sealed record BookingLifecycleResult(int BookingId, string BookingCode, BookingStatus Status, string RowVersion,
    BookingDepositBalance Balance, DateTime? CheckedInAt, RecordedDeposit? Payment, bool IsReplay);

public interface IBookingLifecycleService
{
    Task<Result<BookingLifecycleResult>> RecordDepositAsync(BookingMutation request, decimal amount, PaymentMethod method, CancellationToken ct,
        DepositEvidence? evidence = null);
    Task<Result<BookingLifecycleResult>> CheckInAsync(BookingMutation request, CancellationToken ct);
    Task<Result<BookingLifecycleResult>> RecoverDepositAsync(int bookingId, string requestKey, CancellationToken ct);
}

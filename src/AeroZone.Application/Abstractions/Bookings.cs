using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public sealed record BookingTimes(DateTime Start, DateTime End);
public sealed record AvailabilityRequest(int BranchId, DateOnly Date, int? CourtId = null, BookingTimes? Candidate = null);
public sealed record BookingCourt(int Id, string Name, CourtType Type, int BranchId, string BranchName);
public sealed record AvailabilitySlot(DateTime Start, DateTime End, bool Occupied);
public sealed record CourtAvailability(BookingCourt Court, IReadOnlyList<AvailabilitySlot> Slots);
public sealed record AvailabilityDay(DateOnly Date, IReadOnlyList<CourtAvailability> Courts, Result<BookingGaps>? Candidate);

public interface IAvailabilityService
{
    Task<Result<AvailabilityDay>> ReadCounterAsync(AvailabilityRequest request, CancellationToken ct);
    Task<Result<AvailabilityDay>> ReadOnlineAsync(AvailabilityRequest request, CancellationToken ct);
}

/// <summary>Outside normal branch scope, the lookup reference must come from the authorized exact-phone flow.</summary>
public sealed record CounterCustomerSelection(int CustomerId, Guid? LookupProof = null)
{
    public override string ToString() => nameof(CounterCustomerSelection);
}

public interface IBookingLookupSessions
{
    void Revoke(string sessionBinding);
}

public sealed record BookingSlot(int CourtId, BookingTimes Times);
public sealed record BookingContact(string? Name, string? Phone, string? Notes)
{
    public override string ToString() => nameof(BookingContact);
}

public sealed record BookingPreview(BookingCourt Court, BookingPriceQuote Quote);
public sealed record CreatedBooking(int Id, string Code, BookingStatus Status, BookingChannel Channel,
    BookingPreview Preview, DateTime? DepositDeadlineAt, DateTime? HoldExpiresAt);

/// <summary>Internal service contract. Online creation supports payment at the counter only.</summary>
public interface IBookingService
{
    Task<Result<BookingPreview>> PreviewCounterAsync(BookingSlot slot, CounterCustomerSelection customer, CancellationToken ct);
    Task<Result<BookingPreview>> PreviewOnlineAsync(BookingSlot slot, CancellationToken ct);
    Task<Result<CreatedBooking>> CreateCounterAsync(BookingSlot slot, CounterCustomerSelection customer,
        BookingContact contact, Guid correlationId, CancellationToken ct);
    Task<Result<CreatedBooking>> CreateOnlinePayAtCounterAsync(BookingSlot slot, BookingContact contact,
        Guid correlationId, CancellationToken ct);
}

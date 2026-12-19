using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public sealed record BookingTimes(DateTime Start, DateTime End);
public sealed record AvailabilityRequest(int BranchId, DateOnly Date, int? CourtId = null, BookingTimes? Candidate = null);
public sealed record BookingCourt(int Id, string Name, CourtType Type, int BranchId, string BranchName);
public sealed record AvailabilitySlot(DateTime Start, DateTime End, bool Occupied);
public sealed record CourtAvailability(BookingCourt Court, IReadOnlyList<AvailabilitySlot> Slots);
public sealed record AvailabilityDay(DateOnly Date, IReadOnlyList<CourtAvailability> Courts, Result<BookingGaps>? Candidate)
{
    public DateTime? EarliestOnlineStart { get; init; }
}
public sealed record CounterBookingForm(BookingCourt Court, DateOnly Date, DateTime Start, IReadOnlyList<DateTime> Ends);

public interface IAvailabilityService
{
    Task<Result<int>> ReadCustomerIdAsync(CancellationToken ct);
    Task<Result<IReadOnlyList<BranchChoice>>> ReadOnlineBranchesAsync(CancellationToken ct);
    Task<Result<AvailabilityDay>> ReadCounterAsync(AvailabilityRequest request, CancellationToken ct);
    Task<Result<AvailabilityDay>> ReadOnlineAsync(AvailabilityRequest request, CancellationToken ct);
    Task<Result<CounterBookingForm>> ReadCounterFormAsync(int branchId, int courtId, DateOnly date, int slot, CancellationToken ct);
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

public sealed record BookingPreview(BookingCourt Court, BookingPriceQuote Quote)
{
    public OnlineBookingTerms? OnlineTerms { get; init; }
}

public sealed record OnlineBookingTerms(decimal Original, decimal DiscountPercent, decimal Final, decimal Deposit,
    decimal DepositPercent, int DeadlineHours, int FreeCancelHours, int NoShowGraceMinutes)
{
    public static OnlineBookingTerms From(BookingPriceQuote quote, SettingsSnapshot settings) =>
        new(quote.OriginalAmount, quote.DiscountPercent, quote.FinalAmount, quote.DepositAmount,
            quote.DepositPercentSnapshot, settings.DepositDeadlineHours, settings.FreeCancelHours, settings.NoShowGraceMinutes);
}

public sealed record BookingPhoneProof(AccountOwner Owner, int CustomerId, string Session, string DraftId,
    string Nonce, VerificationScope Scope, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(BookingPhoneProof);
}

public sealed record OnlineBookingConfirmation(BookingSlot Slot, BookingContact Contact, string DraftId, DateTimeOffset DraftExpiresAt,
    bool UpdatePhone, string Terms, BookingPhoneProof? Proof, string? Code)
{
    public OnlinePaymentMethod PaymentMethod { get; init; }
    public override string ToString() => nameof(OnlineBookingConfirmation);
}
public sealed record BookingBlockSnapshot(DateTime Start, DateTime End, decimal PricePerHour, decimal Amount);
public sealed record BookingQuoteSnapshot(BookingTimes Times, DayType DayType, IReadOnlyList<BookingBlockSnapshot> Blocks,
    decimal OriginalAmount, decimal DiscountPercent, decimal FinalAmount, decimal DepositPercentSnapshot, decimal DepositAmount);
public sealed record BookingSnapshot(BookingCourt Court, BookingQuoteSnapshot Quote, int PriceRevision);

/// <summary>The current persisted state of the booking, including when returned by a replay.</summary>
public sealed record CreatedBooking(int Id, string Code, BookingStatus Status, BookingChannel Channel,
    BookingSnapshot Snapshot, DateTime? DepositDeadlineAt, DateTime? HoldExpiresAt, bool IsReplay)
{
    public bool PhoneChanged { get; init; }
}

/// <summary>Internal booking service contract.</summary>
public interface IBookingService
{
    Task<Result<BookingPreview>> PreviewCounterAsync(BookingSlot slot, CounterCustomerSelection customer, CancellationToken ct);
    Task<Result<BookingPreview>> PreviewOnlineAsync(BookingSlot slot, CancellationToken ct);
    Task<Result<CreatedBooking>> CreateCounterAsync(BookingSlot slot, CounterCustomerSelection customer,
        BookingContact contact, string requestKey, Guid correlationId, CancellationToken ct);
    Task<Result<CreatedBooking>> CreateOnlinePayAtCounterAsync(BookingSlot slot, BookingContact contact,
        string requestKey, Guid correlationId, CancellationToken ct);
    Task<Result<CreatedBooking>> ConfirmOnlineAsync(OnlineBookingConfirmation confirmation, string requestKey,
        Guid correlationId, CancellationToken ct);
    Task<Result<CreatedBooking>> ReadOnlineConfirmationAsync(string requestKey, CancellationToken ct);
    Task<Result<CreatedBooking>> ReplayOnlineConfirmationAsync(string draftId, BookingContact contact, bool updatePhone,
        string requestKey, CancellationToken ct, OnlinePaymentMethod paymentMethod = OnlinePaymentMethod.PayAtCounter);
    Task<OnlineBankOffer?> ReadOnlineBankOfferAsync(int courtId, OnlineBookingTerms terms, CancellationToken ct);
    Task<Result<OnlineBookingResult>> ReadOnlineBookingResultAsync(int id, CancellationToken ct);
}

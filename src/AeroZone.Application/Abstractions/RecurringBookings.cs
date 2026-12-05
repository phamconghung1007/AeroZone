using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public sealed record WalkInSlot(int CourtId, DateTime End, DateTime ConfirmedStart);
public sealed record WalkInCourt(BookingCourt Court, Error? Conflict);
public sealed record WalkInAvailability(DateTime Now, BookingTimes Times, IReadOnlyList<WalkInCourt> Courts);

public interface IWalkInService
{
    Task<Result<WalkInAvailability>> ReadWalkInAsync(int branchId, int durationMinutes, CancellationToken ct);
    Task<Result<BookingPreview>> PreviewWalkInAsync(WalkInSlot slot, CounterCustomerSelection? customer, CancellationToken ct);
    Task<Result<CreatedBooking>> CreateWalkInAsync(WalkInSlot slot, CounterCustomerSelection? customer,
        BookingContact contact, string requestKey, Guid correlationId, CancellationToken ct);
    Task<Result<CreatedBooking>> RecoverWalkInAsync(string key, CancellationToken ct);
}

public sealed record FixedScheduleSlot(int CourtId, DayOfWeek DayOfWeek, int StartMinute, int EndMinute, DateOnly StartDate);
public sealed record FixedScheduleInput(FixedScheduleSlot Slot, CounterCustomerSelection Customer, BookingContact Contact);
public sealed record FixedWeek(DateOnly Date, BookingTimes Times, Error? Skip, decimal? Price, decimal? Deposit);
public sealed record FixedPlan(BookingCourt Court, IReadOnlyList<FixedWeek> Weeks, SettingsSnapshot Settings);
public sealed record FixedCreationWeek(DateOnly Date, int? BookingId, string? BookingCode, string? SkipCode);
public sealed record FixedCreated(int ScheduleId, IReadOnlyList<FixedCreationWeek> Weeks, bool IsReplay = false);
public sealed record FixedScheduleRow(int Id, int CourtId, string Court, int BranchId, string Branch, string Customer,
    DayOfWeek DayOfWeek, int StartMinute, int EndMinute, DateOnly StartDate, DateOnly EndDate, bool IsActive, int CreatedCount);
public sealed record FixedSchedulePage(IReadOnlyList<FixedScheduleRow> Rows, int Total, int Page, int PageSize);
public sealed record FixedCancellationWeek(int Id, string Code, DateTime Start, BookingStatus Status, bool Eligible,
    string Version, DateTime? FreeUntil, CancellationAmounts? Amounts);
public sealed record FixedCancellationPreview(FixedScheduleRow Schedule, string Version, string Confirmation,
    IReadOnlyList<FixedCancellationWeek> Weeks, IReadOnlyList<FixedCreationWeek> CreatedWeeks);
public sealed record FixedCancelledWeek(int BookingId, bool Cancelled, int? RefundId);
public sealed record FixedCancelled(int ScheduleId, IReadOnlyList<FixedCancelledWeek> Weeks, bool IsReplay = false)
{
    public int CancelledCount => Weeks.Count(x => x.Cancelled);
}

public interface IFixedScheduleService
{
    Task<Result<FixedSchedulePage>> ListAsync(int page, CancellationToken ct);
    Task<Result<BookingCourt[]>> CourtsAsync(CancellationToken ct);
    Task<Result<FixedCancellationPreview>> DetailAsync(int id, CancellationToken ct);
    Task<Result<FixedPlan>> PreviewAsync(FixedScheduleInput input, CancellationToken ct);
    Task<Result<FixedCreated>> CreateAsync(FixedScheduleInput input, string key, Guid correlation, CancellationToken ct);
    Task<Result<FixedCancelled>> CancelAsync(int id, string rowVersion, string confirmation, string reason,
        string key, Guid correlation, CancellationToken ct);
    Task<Result<FixedCreated>> RecoverCreationAsync(string key, CancellationToken ct);
    Task<Result<FixedCancelled>> RecoverCancellationAsync(int id, string key, CancellationToken ct);
}

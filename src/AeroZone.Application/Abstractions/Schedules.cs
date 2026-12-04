using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public interface IScheduleService
{
    Task<Result<ScheduleBranchList>> ListBranchesAsync(CancellationToken ct);
    Task<Result<ScheduleDay>> ReadAsync(int branchId, DateOnly date, CancellationToken ct);
    Task<Result<ScheduleBookingDetail>> ReadBookingAsync(int id, CancellationToken ct);
}

public sealed record ScheduleBranchList(IReadOnlyList<BranchChoice> Branches, bool CanSelectBranch);
public sealed record ScheduleCourt(int Id, string Name, CourtType Type);
public sealed record ScheduleBooking(int Id, string Code, int CourtId, int StartSlot, int SpanSlots,
    BookingStatus Status, string Customer, string? Phone, decimal Final, decimal Paid, decimal Deposit,
    decimal ReservedRefund, byte[] Version);

public sealed record ScheduleDay(int BranchId, DateOnly Date, DateTimeOffset ServerNow, IReadOnlyList<ScheduleCourt> Courts,
    IReadOnlyList<ScheduleBooking> Bookings)
{
    public int OpenMinute => PriceCoverageValidator.Opening;
    public int CloseMinute => PriceCoverageValidator.Closing;
    public int SlotMinutes => PriceCoverageValidator.Step;
}

public sealed record ScheduleBookingDetail(int Id, string Code, string Branch, string Court, DateTime Start, DateTime End,
    BookingType Type, BookingChannel Channel, BookingStatus Status, string Customer, string? Phone, decimal Original,
    decimal Discount, decimal Final, decimal Deposit, decimal Paid, decimal ReservedRefund, DateTime? DepositDeadline);

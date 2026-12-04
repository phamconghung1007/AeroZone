using AeroZone.Application.Common;
using AeroZone.Domain;
using static AeroZone.Application.PriceCoverageValidator;

namespace AeroZone.Application;

/// <summary>Persisted booking facts, using local datetime2(0) start and end values.</summary>
public sealed record ExistingBookingInterval(int BookingId, int CourtId, DateTime Start, DateTime End, BookingStatus Status);

public sealed record BookingGaps(int BeforeMinutes, int AfterMinutes);

public static class BookingOccupancyRules
{
    public static bool IsValidStoredInterval(ExistingBookingInterval booking) =>
        booking.BookingId > 0 && Enum.IsDefined(booking.Status) &&
        BookingInterval.ValidateBounds(booking.Start, booking.End, Abstractions.SystemSettingRules.MaxDuration.Max) is null;

    /// <summary>Checks create or reschedule. The caller authorizes any excluded booking ID.</summary>
    public static Result<BookingGaps> Validate(int courtId, BookingInterval candidate,
        IEnumerable<ExistingBookingInterval> existing, int? excludedBookingId = null)
    {
        if (courtId <= 0 || candidate is null || existing is null || excludedBookingId is <= 0)
            return InvalidSchedule();

        var midnight = candidate.Start.Date.Ticks;
        var opening = midnight + Opening * TimeSpan.TicksPerMinute;
        var closing = midnight + Closing * TimeSpan.TicksPerMinute;
        var previousEnd = opening;
        var nextStart = closing;
        var overlaps = false;

        foreach (var booking in existing)
        {
            if (booking is null)
                return InvalidSchedule();
            if (booking.CourtId != courtId || booking.BookingId == excludedBookingId || booking.Status == BookingStatus.Cancelled)
                continue;
            if (!IsValidStoredInterval(booking))
                return InvalidSchedule();
            if (booking.End.Ticks <= opening || booking.Start.Ticks >= closing)
                continue;

            overlaps |= candidate.Start < booking.End && booking.Start < candidate.End;

            if (booking.End <= candidate.Start)
                previousEnd = Math.Max(previousEnd, booking.End.Ticks);
            if (booking.Start >= candidate.End)
                nextStart = Math.Min(nextStart, booking.Start.Ticks);
        }

        if (overlaps)
            return Result<BookingGaps>.Fail(new Error("BKG_OVERLAP", "Sân đã có người đặt trong khung giờ này."));

        var before = candidate.Start.Ticks - previousEnd;
        var after = nextStart - candidate.End.Ticks;
        if (before == Step * TimeSpan.TicksPerMinute || after == Step * TimeSpan.TicksPerMinute)
            return Result<BookingGaps>.Fail(new Error("BKG_GAP_30",
                "Lịch đặt này để lại khoảng trống 30 phút không thể sử dụng. Vui lòng chọn giờ sát lịch kề bên hoặc chừa từ 60 phút."));

        return Result<BookingGaps>.Ok(new BookingGaps((int)(before / TimeSpan.TicksPerMinute),
            (int)(after / TimeSpan.TicksPerMinute)));
    }

    private static Result<BookingGaps> InvalidSchedule() =>
        Result<BookingGaps>.Fail(new Error("VAL_FORMAT", "Dữ liệu lịch sân không hợp lệ."));
}

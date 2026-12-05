using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;

namespace AeroZone.Application;

public static class FixedScheduleRules
{
    public static Result<BookingTimes[]> Occurrences(FixedScheduleSlot slot)
    {
        if (slot.CourtId <= 0 || !Enum.IsDefined(slot.DayOfWeek) || slot.StartDate.DayOfWeek != slot.DayOfWeek ||
            slot.StartDate.DayNumber > DateOnly.MaxValue.DayNumber - 22 ||
            slot.StartMinute is < 360 or >= 1440 || slot.EndMinute is <= 360 or > 1440)
            return Result<BookingTimes[]>.Fail(new("VAL_FORMAT", "Sân, ngày bắt đầu, thứ hoặc khung giờ không hợp lệ."));
        var first = slot.StartDate.ToDateTime(TimeOnly.MinValue);
        var start = first.AddMinutes(slot.StartMinute);
        var end = first.AddMinutes(slot.EndMinute);
        if (BookingInterval.ValidateBounds(start, end, SystemSettingRules.MaxDuration.Max) is { } error)
            return Result<BookingTimes[]>.Fail(error);

        return Result<BookingTimes[]>.Ok(Enumerable.Range(0, 4)
            .Select(week => new BookingTimes(start.AddDays(7 * week), end.AddDays(7 * week))).ToArray());
    }
}

using AeroZone.Application.Abstractions;
using AeroZone.Domain;

namespace AeroZone.Application;

public static class BookingMaintenanceRules
{
    public static BookingTermination? Due(BookingStatus status, BookingChannel channel, BookingType type,
        DateTime start, DateTime end, DateTime? deadline, DateTime? hold, int graceMinutes, DateTime now)
    {
        if (start >= end || type == BookingType.WalkIn)
            return null;

        return status switch
        {
            BookingStatus.Pending when channel == BookingChannel.Online && deadline is { } d && hold is { } h &&
                d <= h && h <= start && now >= h => BookingTermination.DepositExpired,
            BookingStatus.Pending when channel is BookingChannel.Counter or BookingChannel.System &&
                deadline is null && hold is null && now >= start => BookingTermination.DepositExpired,
            BookingStatus.Confirmed when SystemSettingRules.NoShowGrace.Accepts(graceMinutes) &&
                (now >= end || now - start > TimeSpan.FromMinutes(graceMinutes)) => BookingTermination.NoShow,
            _ => null
        };
    }
}

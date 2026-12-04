using AeroZone.Domain;
using static AeroZone.Application.PriceCoverageValidator;

namespace AeroZone.Application;

public static class ScheduleGeometry
{
    public static (int StartSlot, int SpanSlots)? Locate(DateOnly date, ExistingBookingInterval booking)
    {
        if (booking.CourtId <= 0 || booking.Status == BookingStatus.Cancelled ||
            date != DateOnly.FromDateTime(booking.Start) || !BookingOccupancyRules.IsValidStoredInterval(booking))
            return null;

        return ((int)(booking.Start.TimeOfDay.TotalMinutes - Opening) / Step,
            (int)(booking.End - booking.Start).TotalMinutes / Step);
    }
}

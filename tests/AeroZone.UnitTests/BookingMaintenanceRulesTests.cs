using AeroZone.Application;
using AeroZone.Domain;
using Xunit;

namespace AeroZone.UnitTests;

public sealed class BookingMaintenanceRulesTests
{
    private static readonly DateTime Start = new(2026, 12, 6, 10, 0, 0);

    [Fact]
    public void HardDeadlineStartAndGraceBoundariesAreDistinct()
    {
        var deadline = Start.AddMinutes(-20);
        var hold = Start.AddMinutes(-10);
        var end = Start.AddHours(1);
        Assert.Null(Due(BookingStatus.Pending, BookingChannel.Online, deadline.AddSeconds(1), deadline, hold));
        Assert.Equal(BookingTermination.DepositExpired, Due(BookingStatus.Pending, BookingChannel.Online, hold, deadline, hold));
        Assert.Null(Due(BookingStatus.Pending, BookingChannel.Counter, Start.AddSeconds(-1)));
        Assert.Equal(BookingTermination.DepositExpired, Due(BookingStatus.Pending, BookingChannel.Counter, Start));
        Assert.Equal(BookingTermination.DepositExpired, Due(BookingStatus.Pending, BookingChannel.System, Start));
        Assert.Null(Due(BookingStatus.Confirmed, BookingChannel.Counter, Start.AddMinutes(30)));
        Assert.Equal(BookingTermination.NoShow, Due(BookingStatus.Confirmed, BookingChannel.Counter, Start.AddMinutes(30).AddSeconds(1)));
        Assert.Equal(BookingTermination.NoShow, Due(BookingStatus.Confirmed, BookingChannel.Counter, end, grace: 120));
        foreach (var status in new[] { BookingStatus.NoShow, BookingStatus.CheckedIn, BookingStatus.Completed, BookingStatus.Cancelled })
            Assert.Null(Due(status, BookingChannel.Counter, end));
    }

    private static BookingTermination? Due(BookingStatus status, BookingChannel channel, DateTime now,
        DateTime? deadline = null, DateTime? hold = null, int grace = 30) => BookingMaintenanceRules.Due(status, channel,
        channel == BookingChannel.System ? BookingType.Fixed : BookingType.Single, Start, Start.AddHours(1), deadline, hold, grace, now);
}

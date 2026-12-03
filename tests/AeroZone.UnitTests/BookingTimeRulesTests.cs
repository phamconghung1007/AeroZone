using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using Xunit;

namespace AeroZone.UnitTests;

public sealed class BookingTimeRulesTests
{
    internal static readonly SettingsSnapshot Settings = new(30, 60, 240, 2, 24, 15, 3, 5, 15, 5, 30);
    internal static readonly DateTime Wednesday = new(2026, 12, 2);
    internal static DateTime At(int minute) => Wednesday.AddMinutes(minute);
    internal static DateTimeOffset LocalNow(int minute, int seconds = 0) =>
        new(At(minute).AddSeconds(seconds), TimeSpan.FromHours(7));

    [Theory]
    [InlineData(360, 420, 240, 60, null)]
    [InlineData(1380, 1440, 240, 60, null)]
    [InlineData(330, 420, 240, 0, "BKG_OUTSIDE_HOURS")]
    [InlineData(1380, 1470, 240, 0, "BKG_OUTSIDE_HOURS")]
    [InlineData(600, 330, 240, 0, "BKG_OUTSIDE_HOURS")]
    [InlineData(600, 420, 240, 0, "BKG_DURATION_MIN")]
    [InlineData(600, 600, 240, 0, "BKG_DURATION_MIN")]
    [InlineData(600, 630, 240, 0, "BKG_DURATION_MIN")]
    [InlineData(615, 630, 240, 0, "BKG_INVALID_MINUTE")]
    [InlineData(600, 840, 240, 240, null)]
    [InlineData(600, 870, 240, 0, "BKG_DURATION_MAX")]
    [InlineData(600, 720, 120, 120, null)]
    [InlineData(600, 750, 120, 0, "BKG_DURATION_MAX")]
    [InlineData(600, 960, 360, 360, null)]
    [InlineData(360, 1440, 1080, 1080, null)]
    [InlineData(600, 660, 0, 0, "VAL_FORMAT")]
    [InlineData(600, 660, 61, 0, "VAL_FORMAT")]
    [InlineData(600, 660, 1110, 0, "VAL_FORMAT")]
    public void OperatingDayAlignmentAndDuration(int start, int end, int max, int minutes, string? error)
    {
        var result = BookingTimeRules.Validate(At(start), At(end), BookingChannel.Counter, LocalNow(360),
            Settings with { MaxDurationMinutes = max });
        Assert.Equal(error, result.Error?.Code);
        if (error is null)
        {
            var interval = Assert.IsType<BookingInterval>(result.Data);
            Assert.Equal(DateOnly.FromDateTime(Wednesday), interval.OperatingDate);
            Assert.Equal(At(end), interval.End);
            Assert.Equal(DateTimeKind.Unspecified, interval.End.Kind);
            Assert.Equal(minutes, interval.DurationMinutes);
        }
    }

    [Fact]
    public void RejectsMisalignedSecondsAndNonlocalInputs()
    {
        var start = At(600);
        var end = At(660);
        Assert.Equal("BKG_INVALID_MINUTE", BookingTimeRules.Validate(start.AddTicks(1), end, BookingChannel.Counter, LocalNow(360), Settings).Error?.Code);
        Assert.Equal("BKG_INVALID_MINUTE", BookingTimeRules.Validate(start, end.AddSeconds(1), BookingChannel.Counter, LocalNow(360), Settings).Error?.Code);
        Assert.Equal("VAL_FORMAT", BookingTimeRules.Validate(DateTime.SpecifyKind(start, DateTimeKind.Utc), end, BookingChannel.Counter, LocalNow(360), Settings).Error?.Code);
        Assert.Equal("VAL_FORMAT", BookingTimeRules.Validate(start, end, BookingChannel.Counter, LocalNow(360),
            Settings with { MinDurationMinutes = 30 }).Error?.Code);
    }

    [Theory]
    [InlineData(BookingChannel.Counter, 600, 0, 600, 30, null)]
    [InlineData(BookingChannel.Counter, 600, 1, 600, 30, "BKG_PAST")]
    [InlineData(BookingChannel.System, 600, 1, 600, 30, "BKG_PAST")]
    [InlineData(BookingChannel.Online, 600, 0, 630, 30, null)]
    [InlineData(BookingChannel.Online, 600, 1, 630, 30, "BKG_PAST")]
    [InlineData(BookingChannel.Online, 600, 1, 660, 30, null)]
    [InlineData(BookingChannel.Online, 1410, 0, 1800, 390, null)]
    [InlineData(BookingChannel.Online, 1410, 1, 1800, 390, "BKG_PAST")]
    [InlineData(BookingChannel.Online, 600, 0, 2040, 1440, null)]
    [InlineData(BookingChannel.Online, 600, 0, 630, 0, "VAL_FORMAT")]
    [InlineData(BookingChannel.Online, 600, 0, 660, 45, "VAL_FORMAT")]
    [InlineData(BookingChannel.Online, 600, 0, 2040, 1470, "VAL_FORMAT")]
    public void OrdinaryAndOnlineCompareExactSecond(BookingChannel channel, int now, int seconds, int start, int lead, string? error)
    {
        var result = BookingTimeRules.Validate(At(start), At(start + 60), channel,
            LocalNow(now, seconds).ToUniversalTime().AddMilliseconds(999), Settings with { MinOnlineLeadMinutes = lead });
        Assert.Equal(error, result.Error?.Code);
    }

    [Theory]
    [InlineData(1038, 1080, 1020, null)]
    [InlineData(360, 420, 360, null)]
    [InlineData(1020, 1080, 1020, null)]
    [InlineData(1050, 1110, 1050, null)]
    [InlineData(1380, 1440, 1380, null)]
    [InlineData(1410, 1440, 0, "BKG_DURATION_MIN")]
    [InlineData(359, 450, 0, "BKG_OUTSIDE_HOURS")]
    [InlineData(1038, 1038, 0, "BKG_PAST")]
    [InlineData(1038, 1095, 0, "BKG_INVALID_MINUTE")]
    [InlineData(1038, 2520, 0, "BKG_OUTSIDE_HOURS")]
    [InlineData(1038, 1320, 0, "BKG_DURATION_MAX")]
    public void WalkInDerivesStartAndChecksEnd(int now, int end, int start, string? error)
    {
        var result = BookingTimeRules.NormalizeWalkIn(At(end), LocalNow(now).ToUniversalTime().AddMilliseconds(999), Settings);
        Assert.Equal(error, result.Error?.Code);
        if (error is null)
        {
            Assert.Equal(At(start), result.Data?.Start);
            Assert.Equal(At(end), result.Data?.End);
            Assert.True(result.Data?.IsWalkIn);
        }
    }

    [Fact]
    public void MissingSettingsAndUnrepresentableLocalNowFailClosed()
    {
        Assert.Equal("VAL_FORMAT", BookingTimeRules.Validate(At(600), At(660), BookingChannel.Counter, LocalNow(360), null!).Error?.Code);
        Assert.Equal("VAL_FORMAT", BookingTimeRules.NormalizeWalkIn(At(660), LocalNow(600), null!).Error?.Code);
        Assert.Equal("VAL_FORMAT", BookingTimeRules.Validate(At(600), At(660), BookingChannel.Counter, DateTimeOffset.MaxValue, Settings).Error?.Code);
        Assert.Equal("VAL_FORMAT", BookingTimeRules.NormalizeWalkIn(At(660), DateTimeOffset.MaxValue, Settings).Error?.Code);
    }
}

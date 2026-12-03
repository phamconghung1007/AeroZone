using AeroZone.Application;
using AeroZone.Domain;
using Xunit;
using static AeroZone.UnitTests.BookingTimeRulesTests;

namespace AeroZone.UnitTests;

public sealed class BookingOccupancyRulesTests
{
    private static BookingInterval Candidate(int start, int end) =>
        Assert.IsType<BookingInterval>(BookingTimeRules.Validate(At(start), At(end), BookingChannel.Counter, LocalNow(360), Settings).Data);

    private static ExistingBookingInterval Existing(int id, int start, int end, BookingStatus status = BookingStatus.Confirmed,
        int court = 1) => new(id, court, At(start), At(end), status);

    [Theory]
    [InlineData(540, 600, 0, 60)]
    [InlineData(570, 630, null, null)]
    [InlineData(540, 630, null, null)]
    [InlineData(570, 660, null, null)]
    [InlineData(600, 660, 60, 0)]
    [InlineData(390, 450, null, null)]
    public void SrsGapExamples(int start, int end, int? before, int? after)
    {
        var result = BookingOccupancyRules.Validate(1, Candidate(start, end), [Existing(2, 660, 720), Existing(1, 480, 540)]);
        if (before is null)
            Assert.Equal("BKG_GAP_30", result.Error?.Code);
        else
            Assert.Equal(new BookingGaps(before.Value, after!.Value), result.Data);
    }

    [Theory]
    [InlineData(360, 420, 0, 1020)]
    [InlineData(390, 450, null, null)]
    [InlineData(1320, 1410, null, null)]
    [InlineData(1380, 1440, 1020, 0)]
    public void EmptyCourtUsesOperatingDayBounds(int start, int end, int? before, int? after)
    {
        var result = BookingOccupancyRules.Validate(1, Candidate(start, end), []);
        if (before is null)
            Assert.Equal("BKG_GAP_30", result.Error?.Code);
        else
            Assert.Equal(new BookingGaps(before.Value, after!.Value), result.Data);
    }

    [Theory]
    [InlineData(600, 720, BookingStatus.Confirmed)]
    [InlineData(570, 630, BookingStatus.Pending)]
    [InlineData(690, 750, BookingStatus.CheckedIn)]
    [InlineData(570, 750, BookingStatus.Completed)]
    [InlineData(630, 690, BookingStatus.NoShow)]
    public void OverlapPrecedesGapForEveryBlockingStatus(int start, int end, BookingStatus status)
    {
        var result = BookingOccupancyRules.Validate(1, Candidate(600, 720),
            [Existing(1, 510, 570), Existing(2, start, end, status), Existing(3, 690, 750)]);
        Assert.Equal("BKG_OVERLAP", result.Error?.Code);
        Assert.Equal("BKG_OVERLAP", BookingOccupancyRules.Validate(1, Candidate(600, 720),
            [Existing(1, 510, 570), Existing(2, start, end, status)]).Error?.Code);
    }

    [Fact]
    public void NearestNeighborsIgnoreOtherDatesCourtsCancelledAndOldGaps()
    {
        var existing = new[]
        {
            Existing(1, 840, 900), Existing(2, 390, 450), Existing(3, 540, 600),
            Existing(4, 750, 810, BookingStatus.Cancelled), Existing(5, 750, 810, court: 2),
            Existing(6, 600, 720, BookingStatus.Cancelled), Existing(7, 2040, 2160),
            Existing(8, 750, 810) with { Start = At(-690), End = At(-630) }
        };
        var candidate = Candidate(600, 720);
        Assert.Equal(new BookingGaps(0, 120), BookingOccupancyRules.Validate(1, candidate, existing).Data);
        Assert.Equal(new BookingGaps(0, 120), BookingOccupancyRules.Validate(1, candidate, existing.Reverse()).Data);
    }

    [Fact]
    public void RescheduleExcludesOnlyTheAuthorizedBookingFromBothRules()
    {
        var candidate = Candidate(600, 720);
        var original = Existing(1, 630, 750);
        var another = Existing(2, 630, 750);
        var neighbor = Existing(1, 510, 570);
        Assert.Equal("BKG_OVERLAP", BookingOccupancyRules.Validate(1, candidate, [original]).Error?.Code);
        Assert.True(BookingOccupancyRules.Validate(1, candidate, [original], excludedBookingId: 1).IsSuccess);
        Assert.Equal("BKG_OVERLAP", BookingOccupancyRules.Validate(1, candidate, [original, another], excludedBookingId: 1).Error?.Code);
        Assert.Equal("BKG_GAP_30", BookingOccupancyRules.Validate(1, candidate, [neighbor]).Error?.Code);
        Assert.True(BookingOccupancyRules.Validate(1, candidate, [neighbor], excludedBookingId: 1).IsSuccess);
    }

    [Fact]
    public void MalformedOccupancyFailsClosedInAnyOrder()
    {
        var candidate = Candidate(600, 720);
        var overlap = Existing(1, 600, 720);
        foreach (var malformed in new[]
        {
            Existing(2, 720, 780, (BookingStatus)99),
            Existing(2, 690, 630),
            Existing(2, 570, 630) with { End = At(630).AddTicks(1) },
            Existing(2, 1380, 1470),
            Existing(0, 720, 780),
            null!
        })
        {
            Assert.Equal("VAL_FORMAT", BookingOccupancyRules.Validate(1, candidate, [overlap, malformed]).Error?.Code);
            Assert.Equal("VAL_FORMAT", BookingOccupancyRules.Validate(1, candidate, [malformed, overlap]).Error?.Code);
        }
        Assert.Equal("VAL_FORMAT", BookingOccupancyRules.Validate(1, null!, []).Error?.Code);
        Assert.Equal("VAL_FORMAT", BookingOccupancyRules.Validate(1, candidate, null!).Error?.Code);
    }

    [Fact]
    public void WalkInNormalizationStillRequiresOverlapAndGapChecks()
    {
        var interval = Assert.IsType<BookingInterval>(BookingTimeRules.NormalizeWalkIn(At(660), LocalNow(618), Settings).Data);
        Assert.Equal("BKG_OVERLAP", BookingOccupancyRules.Validate(1, interval, [Existing(1, 630, 690)]).Error?.Code);
        Assert.Equal("BKG_GAP_30", BookingOccupancyRules.Validate(1, interval, [Existing(1, 690, 750)]).Error?.Code);
    }
}

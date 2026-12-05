using AeroZone.Application;
using Xunit;

namespace AeroZone.UnitTests;

public sealed class FixedScheduleRulesTests
{
    [Theory]
    [InlineData(27, DayOfWeek.Sunday)]
    [InlineData(26, DayOfWeek.Saturday)]
    public void FourWeeksCrossYearAndMidnight(int startDay, DayOfWeek day)
    {
        var date = new DateOnly(2026, 12, startDay);
        var weeks = Assert.IsType<AeroZone.Application.Abstractions.BookingTimes[]>(
            FixedScheduleRules.Occurrences(new(1, day, 1380, 1440, date)).Data);
        Assert.Equal(new[] { 0, 7, 14, 21 }, weeks.Select(x => DateOnly.FromDateTime(x.Start).DayNumber - date.DayNumber));
        Assert.All(weeks, week =>
        {
            Assert.Equal(day, week.Start.DayOfWeek);
            Assert.Equal(week.Start.Date.AddDays(1), week.End);
        });
    }

    [Fact]
    public void MismatchedWeekdayMisalignmentAndOverflowFailClosed()
    {
        var date = new DateOnly(2026, 12, 27);
        Assert.False(FixedScheduleRules.Occurrences(new(1, DayOfWeek.Monday, 600, 660, date)).IsSuccess);
        Assert.False(FixedScheduleRules.Occurrences(new(1, DayOfWeek.Sunday, 601, 661, date)).IsSuccess);
        Assert.False(FixedScheduleRules.Occurrences(new(1, DateOnly.MaxValue.DayOfWeek, 600, 660, DateOnly.MaxValue)).IsSuccess);
    }
}

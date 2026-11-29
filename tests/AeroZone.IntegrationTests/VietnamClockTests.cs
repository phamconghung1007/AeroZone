using AeroZone.Infrastructure.Time;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class VietnamClockTests
{
    [Theory]
    [InlineData(16, 59, 29, 23, 59)]
    [InlineData(17, 0, 30, 0, 0)]
    [InlineData(17, 1, 30, 0, 1)]
    public void ConvertsUtcAcrossVietnamMidnight(
        int utcHour, int utcMinute, int localDay, int localHour, int localMinute)
    {
        var instant = new DateTimeOffset(2026, 11, 29, utcHour, utcMinute, 0, TimeSpan.Zero);
        var clock = new VietnamClock(new FixedTimeProvider(instant));

        var now = clock.Now;

        Assert.Equal(instant, now.ToUniversalTime());
        Assert.Equal(TimeSpan.FromHours(7), now.Offset);
        Assert.Equal(new DateTime(2026, 11, localDay, localHour, localMinute, 0), now.DateTime);
    }

    private sealed class FixedTimeProvider(DateTimeOffset instant) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => instant;
    }
}

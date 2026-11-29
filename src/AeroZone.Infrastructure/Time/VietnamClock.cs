using AeroZone.Application.Abstractions;

namespace AeroZone.Infrastructure.Time;

public sealed class VietnamClock(TimeProvider timeProvider) : IClock
{
    private static readonly TimeZoneInfo VietnamTimeZone =
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");

    public DateTimeOffset Now => TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), VietnamTimeZone);
}

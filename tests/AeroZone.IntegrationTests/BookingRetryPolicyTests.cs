using AeroZone.Infrastructure.Bookings;
using Xunit;

namespace AeroZone.IntegrationTests;

public sealed class BookingRetryPolicyTests
{
    [Fact]
    public void RetryAllowListAndBackoffAreBounded()
    {
        Assert.All(new[] { 1205, 1222, 51020, -2 }, code => Assert.True(BookingSqlFailures.IsTransientNumber(code)));
        Assert.All(new[] { 229, 515, 547, 2601, 2627, 51099 }, code => Assert.False(BookingSqlFailures.IsTransientNumber(code)));
        Assert.Equal(3, BookingSqlFailures.MaximumRetries);
        Assert.Equal(2, BookingSqlFailures.MaximumRecoveryRetries);
        Assert.Equal(new[] { 20d, 40d, 60d }, Enumerable.Range(0, 3).Select(i => BookingSqlFailures.Backoff(i).TotalMilliseconds));
    }
}

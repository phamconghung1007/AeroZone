using System.Threading.RateLimiting;
using AeroZone.Application.Abstractions;

namespace AeroZone.Web.Identity;

internal sealed class AccountAttemptLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> limiter = PartitionedRateLimiter.Create<string, string>(key =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10, Window = TimeSpan.FromMinutes(1)
        }));

    internal bool Allow(string operation, string browser, AccountOwner? owner)
    {
        using var flow = limiter.AttemptAcquire(operation + ":flow:" + browser);
        if (!flow.IsAcquired)
            return false;
        if (owner is null)
            return true;
        using var account = limiter.AttemptAcquire(operation + ":user:" + owner.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return account.IsAcquired;
    }

    public void Dispose() => limiter.Dispose();
}

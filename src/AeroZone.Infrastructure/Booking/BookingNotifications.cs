using AeroZone.Application.Abstractions;
using Microsoft.Extensions.Logging;

namespace AeroZone.Infrastructure.Bookings;

internal sealed class NoBookingNotifier : IBookingNotifier
{
    public Task ChangedAsync(IReadOnlyCollection<ScheduleChange> changes, CancellationToken ct) => Task.CompletedTask;
}

internal sealed class BookingNotifications(IBookingNotifier notifier, ILogger<BookingNotifications> logger)
{
    internal async Task PublishAsync(IEnumerable<ScheduleChange> changes)
    {
        var unique = changes.Distinct().ToArray();
        if (unique.Length == 0)
            return;

        // A committed write can outlive its original HTTP request.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await notifier.ChangedAsync(unique, timeout.Token).WaitAsync(timeout.Token);
        }
        catch (Exception)
        {
            logger.LogWarning("Could not publish a committed schedule invalidation.");
        }
    }
}

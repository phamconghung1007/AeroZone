using AeroZone.Application.Common;

namespace AeroZone.Application.Abstractions;

public sealed record ScheduleChange(int BranchId, DateOnly? Day);

public interface IBookingNotifier
{
    Task ChangedAsync(IReadOnlyCollection<ScheduleChange> changes, CancellationToken ct);
}

public interface IBookingMaintenance
{
    Task<int[]> FindDueAsync(int afterId, int limit, CancellationToken ct);
    Task<Result<bool>> ProcessAsync(int bookingId, CancellationToken ct);
}

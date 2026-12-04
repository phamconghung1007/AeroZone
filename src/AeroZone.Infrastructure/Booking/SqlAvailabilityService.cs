using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Infrastructure.Management;
using static AeroZone.Application.PriceCoverageValidator;
using static AeroZone.Infrastructure.Bookings.BookingReads;
using Microsoft.EntityFrameworkCore;

namespace AeroZone.Infrastructure.Bookings;

internal sealed class SqlAvailabilityService(ManagementStore store, IClock clock) : IAvailabilityService
{
    public Task<Result<AvailabilityDay>> ReadCounterAsync(AvailabilityRequest request, CancellationToken ct) =>
        ReadAsync(request, BookingChannel.Counter, ct);

    public Task<Result<AvailabilityDay>> ReadOnlineAsync(AvailabilityRequest request, CancellationToken ct) =>
        ReadAsync(request, BookingChannel.Online, ct);

    private async Task<Result<AvailabilityDay>> ReadAsync(AvailabilityRequest request, BookingChannel channel, CancellationToken ct)
    {
        if (request is null || request.BranchId <= 0 || request.CourtId is <= 0 || request.Date == DateOnly.MaxValue ||
            request.Candidate is { } times && (request.CourtId is null || DateOnly.FromDateTime(times.Start) != request.Date))
            return Result<AvailabilityDay>.Fail(Invalid);

        await using var db = await store.OpenAsync(ct);
        var now = clock.Now;
        var actor = await ActorAsync(store, db, channel, LocalSecond(now), ct);
        if (actor is null || channel == BookingChannel.Counter && !ManagementStore.InBranch(actor, request.BranchId) ||
            channel == BookingChannel.Online && !await OwnedCustomer(db, actor.Id).AnyAsync(ct))
            return Result<AvailabilityDay>.Fail(Forbidden);

        var courts = await Courts(db, actor, request.BranchId, request.CourtId).ToArrayAsync(ct);
        if (courts.Length == 0 && (request.CourtId is not null ||
            !await db.Branches.AnyAsync(x => x.Id == request.BranchId && x.IsActive, ct)))
            return Result<AvailabilityDay>.Fail(Unavailable);

        var existing = courts.Length == 0 ? [] : await OccupancyAsync(db, request.Date, courts.Select(x => x.Id).ToArray(), ct);
        if (existing.Any(booking => !BookingOccupancyRules.IsValidStoredInterval(booking)))
            return Result<AvailabilityDay>.Fail(Invalid);
        var byCourt = existing.ToLookup(x => x.CourtId);
        var midnight = request.Date.ToDateTime(TimeOnly.MinValue);
        var grid = courts.Select(court => new CourtAvailability(court, Array.AsReadOnly(
            Enumerable.Range(0, MaxRows).Select(slot =>
            {
                var start = midnight.AddMinutes(Opening + slot * Step);
                var end = start.AddMinutes(Step);
                return new AvailabilitySlot(start, end, byCourt[court.Id].Any(x => start < x.End && x.Start < end));
            }).ToArray()))).ToArray();

        Result<BookingGaps>? candidate = null;
        if (request.Candidate is { } interval)
        {
            var settings = await SettingsAsync(db, ct);
            if (settings is null)
                return Result<AvailabilityDay>.Fail(InvalidSettings);
            var time = BookingTimeRules.Validate(interval.Start, interval.End, channel, now, settings);
            candidate = time.Data is { } valid
                ? BookingOccupancyRules.Validate(courts[0].Id, valid, byCourt[courts[0].Id])
                : Result<BookingGaps>.Fail(time.Error!);
        }
        return Result<AvailabilityDay>.Ok(new(request.Date, Array.AsReadOnly(grid), candidate));
    }
}

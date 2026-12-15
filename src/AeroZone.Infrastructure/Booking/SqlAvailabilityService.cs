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
    public async Task<Result<int>> ReadCustomerIdAsync(CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var owner = await store.ReadOnlineOwnerAsync(db, LocalSecond(clock.Now), ct);
        return owner is null ? Result<int>.Fail(Forbidden) : Result<int>.Ok(owner.Customer.Id);
    }

    public async Task<Result<IReadOnlyList<BranchChoice>>> ReadOnlineBranchesAsync(CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        if (await store.ReadOnlineOwnerAsync(db, LocalSecond(clock.Now), ct) is null)
            return Result<IReadOnlyList<BranchChoice>>.Fail(Forbidden);
        var branches = await db.Branches.Where(x => x.IsActive).OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new BranchChoice(x.Id, x.Name, x.IsActive)).ToArrayAsync(ct);
        return Result<IReadOnlyList<BranchChoice>>.Ok(branches);
    }

    public Task<Result<AvailabilityDay>> ReadCounterAsync(AvailabilityRequest request, CancellationToken ct) =>
        ReadAsync(request, BookingChannel.Counter, ct);

    public Task<Result<AvailabilityDay>> ReadOnlineAsync(AvailabilityRequest request, CancellationToken ct) =>
        ReadAsync(request, BookingChannel.Online, ct);

    public async Task<Result<CounterBookingForm>> ReadCounterFormAsync(int branchId, int courtId, DateOnly date,
        int slot, CancellationToken ct)
    {
        if (branchId <= 0 || courtId <= 0 || date == DateOnly.MaxValue || slot is < 0 or >= MaxRows)
            return Result<CounterBookingForm>.Fail(Invalid);
        await using var db = await store.OpenAsync(ct);
        var now = clock.Now;
        var actor = await ActorAsync(store, db, BookingChannel.Counter, LocalSecond(now), ct);
        if (actor is null || !ManagementStore.InBranch(actor, branchId))
            return Result<CounterBookingForm>.Fail(Forbidden);
        var court = await Courts(db, actor, null, courtId).SingleOrDefaultAsync(ct);
        if (court is null)
            return Result<CounterBookingForm>.Fail(await MissingCounterCourtAsync(db, actor, courtId, ct));
        if (court.BranchId != branchId)
            return Result<CounterBookingForm>.Fail(Invalid);
        var settings = await SettingsAsync(db, ct);
        if (settings is null)
            return Result<CounterBookingForm>.Fail(InvalidSettings);
        var day = date.ToDateTime(TimeOnly.MinValue);
        var start = day.AddMinutes(Opening + slot * Step);
        var first = start.AddMinutes(settings.MinDurationMinutes);
        var last = Math.Min(day.AddDays(1).Ticks, start.AddMinutes(settings.MaxDurationMinutes).Ticks);
        var interval = BookingTimeRules.Validate(start, first, BookingChannel.Counter, now, settings);
        if (!interval.IsSuccess)
            return Result<CounterBookingForm>.Fail(interval.Error!);
        var occupied = await OccupancyAsync(db, date, [courtId], ct);
        if (occupied.Any(x => !BookingOccupancyRules.IsValidStoredInterval(x)))
            return Result<CounterBookingForm>.Fail(Invalid);
        if (occupied.Any(x => x.Start < first && x.End > start))
            return Result<CounterBookingForm>.Fail(new("BKG_OVERLAP", "Khung giờ vừa được người khác đặt.", "end"));
        var ends = new List<DateTime>();
        for (var ticks = first.Ticks; ticks <= last; ticks += TimeSpan.FromMinutes(Step).Ticks)
            ends.Add(new DateTime(ticks));
        return Result<CounterBookingForm>.Ok(new(court, date, start, ends));
    }

    private async Task<Result<AvailabilityDay>> ReadAsync(AvailabilityRequest request, BookingChannel channel, CancellationToken ct)
    {
        if (request is null || request.BranchId <= 0 || request.CourtId is <= 0 || request.Date == DateOnly.MaxValue ||
            request.Candidate is { } times && (request.CourtId is null || DateOnly.FromDateTime(times.Start) != request.Date))
            return Result<AvailabilityDay>.Fail(Invalid);

        await using var db = await store.OpenAsync(ct);
        var now = clock.Now;
        var actor = channel == BookingChannel.Online
            ? (await store.ReadOnlineOwnerAsync(db, LocalSecond(now), ct))?.Actor
            : await ActorAsync(store, db, channel, LocalSecond(now), ct);
        if (actor is null || channel == BookingChannel.Counter && !ManagementStore.InBranch(actor, request.BranchId))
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

        var needsSettings = request.Candidate is not null || channel == BookingChannel.Online;
        var settings = needsSettings ? await SettingsAsync(db, ct) : null;
        if (needsSettings && settings is null) return Result<AvailabilityDay>.Fail(InvalidSettings);
        Result<BookingGaps>? candidate = null;
        if (request.Candidate is { } interval && settings is not null)
        {
            var time = BookingTimeRules.Validate(interval.Start, interval.End, channel, now, settings);
            candidate = time.Data is { } valid
                ? BookingOccupancyRules.Validate(courts[0].Id, valid, byCourt[courts[0].Id])
                : Result<BookingGaps>.Fail(time.Error!);
        }
        DateTime? earliest = channel == BookingChannel.Online ? LocalSecond(now).AddMinutes(settings!.MinOnlineLeadMinutes) : null;
        return Result<AvailabilityDay>.Ok(new(request.Date, Array.AsReadOnly(grid), candidate) { EarliestOnlineStart = earliest });
    }
}

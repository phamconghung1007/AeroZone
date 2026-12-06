using System.Data;
using System.Globalization;
using System.Text.Json;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Bookings.BookingReads;
using static AeroZone.Infrastructure.Bookings.SqlBookingService;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Bookings;

internal sealed partial class SqlFixedScheduleService
{
    private static readonly Error Inactive = new("FIX_INACTIVE", "Lịch cố định đã ngừng hoạt động.");

    public async Task<Result<FixedCancellationPreview>> DetailAsync(int id, CancellationToken ct)
    {
        if (id <= 0)
            return Result<FixedCancellationPreview>.Fail(Invalid);
        await using var db = await store.OpenAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            if (current.Identity is not { } identity)
                return Result<FixedCancellationPreview>.Fail(Forbidden);
            await LockAsync(db, [ManagementStore.Resource("User", identity.Id)], ct);
            var actor = await ReadActorAsync(db, ct);
            if (actor is null)
                return Result<FixedCancellationPreview>.Fail(Forbidden);
            var source = await LockScheduleAsync(db, actor, id, ct);
            return source.Data is { } data ? await CancellationPreviewAsync(db, data, LocalSecond(clock.Now), ct)
                : Result<FixedCancellationPreview>.Fail(source.Error!);
        }
        catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsTransient(error))
        {
            return Result<FixedCancellationPreview>.Fail(Busy);
        }
    }

    public Task<Result<FixedCancelled>> CancelAsync(int id, string rowVersion, string confirmation, string reason,
        string key, Guid correlation, CancellationToken ct)
    {
        reason = ManagementStore.Clean(reason);
        if (id <= 0 || BookingLifecycleRequest.ParseVersion(rowVersion) is not { } version ||
            confirmation is not { Length: 64 } || !confirmation.All(Uri.IsHexDigit) ||
            !ManagementStore.ValidText(reason, 250) || !BookingRequest.IsValidText(reason))
            return Task.FromResult(Result<FixedCancelled>.Fail(Invalid));
        var hash = HashPayload(new { Id = id, Confirmation = confirmation, Reason = reason });
        return MutateAsync(CancelOperation, key, hash, correlation, id, async (db, actor, changes) =>
        {
            var source = await LockScheduleAsync(db, actor, id, ct);
            if (source.Data is not { } data)
                return Result<FixedCancelled>.Fail(source.Error!);
            if (!data.Schedule.IsActive)
                return Result<FixedCancelled>.Fail(Inactive);
            if (!ManagementStore.SameVersion(data.Schedule.RowVersion, version))
                return Result<FixedCancelled>.Fail(Stale);
            var now = LocalSecond(clock.Now);
            var currentPreview = await CancellationPreviewAsync(db, data, now, ct);
            if (currentPreview.Data is not { } preview)
                return Result<FixedCancelled>.Fail(currentPreview.Error!);
            if (!string.Equals(preview.Confirmation, confirmation, StringComparison.Ordinal))
                return Result<FixedCancelled>.Fail(Stale);
            var outcomes = new List<FixedCancelledWeek>(data.Bookings.Length);
            data.Schedule.IsActive = false;
            foreach (var pair in data.Bookings.Zip(preview.Weeks))
            {
                var (booking, week) = pair;
                if (!week.Eligible)
                {
                    outcomes.Add(new(booking.Id, false, null));
                    continue;
                }
                var refund = SqlBookingReversals.ApplyCancellation(db, booking, week.Amounts!, actor.Id, reason, now);
                await db.SaveChangesAsync(ct);
                store.Record(db, actor, "Booking.Cancelled", booking.Id, correlation,
                    before: new { week.Status }, after: new { FixedScheduleId = id, RefundId = refund?.Id, week.Amounts }, now: now);
                outcomes.Add(new(booking.Id, true, refund?.Id));
                changes.Add(new(data.Row.BranchId, DateOnly.FromDateTime(booking.StartTime)));
            }
            return Result<FixedCancelled>.Ok(new(id, outcomes));
        }, ct);
    }

    private static async Task<Result<LockedSchedule>> LockScheduleAsync(AppDbContext db, User actor, int id, CancellationToken ct)
    {
        var locator = await (
            from schedule in db.FixedSchedules.FromSqlRaw("SELECT * FROM dbo.FixedSchedules WITH (READCOMMITTEDLOCK)").AsNoTracking()
            join court in db.Courts.FromSqlRaw("SELECT * FROM dbo.Courts WITH (READCOMMITTEDLOCK)").AsNoTracking()
                on schedule.CourtId equals court.Id
            where schedule.Id == id
            select new { schedule.CustomerId, schedule.CourtId, court.BranchId }).SingleOrDefaultAsync(ct);
        if (locator is null)
            return Result<LockedSchedule>.Fail(Missing);
        if (!ManagementStore.InBranch(actor, locator.BranchId))
            return Result<LockedSchedule>.Fail(Forbidden);
        await LockAsync(db, [ManagementStore.Resource("Branch", locator.BranchId)], ct, shared: true);
        await LockAsync(db, [ManagementStore.Resource("Customer", locator.CustomerId)], ct);
        await LockAsync(db, [ManagementStore.Resource("Court", locator.CourtId)], ct);
        await LockAsync(db, [ManagementStore.Resource("FixedSchedule", id)], ct);
        var row = await Rows(db, actor, id).SingleOrDefaultAsync(ct);
        var scheduleEntity = await db.FixedSchedules.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null || scheduleEntity is null || row.BranchId != locator.BranchId ||
            scheduleEntity.CourtId != locator.CourtId || scheduleEntity.CustomerId != locator.CustomerId)
            return Result<LockedSchedule>.Fail(Busy);
        var bookingIds = await db.Bookings.AsNoTracking().Where(x => x.FixedScheduleId == id)
            .OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(ct);
        foreach (var bookingId in bookingIds)
            await LockAsync(db, [ManagementStore.Resource("Booking", bookingId)], ct);
        var refundIds = await db.RefundRequests.AsNoTracking().Where(x => x.BookingId != null && bookingIds.Contains(x.BookingId.Value))
            .OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync(ct);
        foreach (var refundId in refundIds)
            await LockAsync(db, [ManagementStore.Resource("RefundRequest", refundId)], ct);
        var children = await db.Bookings.Where(x => x.FixedScheduleId == id).OrderBy(x => x.Id).ToArrayAsync(ct);
        if (!children.Select(x => x.Id).SequenceEqual(bookingIds) ||
            children.Any(x => x.BookingType != BookingType.Fixed || x.Channel != BookingChannel.System ||
                x.CourtId != locator.CourtId || x.CustomerId != locator.CustomerId))
            return Result<LockedSchedule>.Fail(BookingLifecycleRules.InvalidLedger);
        return Result<LockedSchedule>.Ok(new(row, scheduleEntity, children));
    }

    private static async Task<Result<FixedCancellationPreview>> CancellationPreviewAsync(AppDbContext db, LockedSchedule data,
        DateTime now, CancellationToken ct)
    {
        var weeks = new List<FixedCancellationWeek>(data.Bookings.Length);
        foreach (var booking in data.Bookings)
        {
            var version = Convert.ToBase64String(booking.RowVersion);
            if (!data.Schedule.IsActive || !BookingReversalRules.CanCancel(booking.Status, booking.StartTime, now))
            {
                weeks.Add(new(booking.Id, booking.BookingCode, booking.StartTime, booking.Status, false, version, null, null));
                continue;
            }
            var quote = await SqlBookingReversals.QuoteAsync(db, booking, data.Row.BranchId, now, ct);
            if (quote.Data is not { Eligible: true } preview)
                return Result<FixedCancellationPreview>.Fail(quote.Error ?? BookingLifecycleRules.InvalidLedger);
            weeks.Add(new(booking.Id, booking.BookingCode, booking.StartTime, booking.Status, true, version, preview.FreeUntil, preview.Amounts));
        }
        var revision = Convert.ToBase64String(data.Schedule.RowVersion);
        var confirmation = HashPayload(new { data.Schedule.Id, data.Schedule.IsActive, Weeks = weeks });
        var entityId = data.Schedule.Id.ToString(CultureInfo.InvariantCulture);
        var creation = await db.AuditLogs.AsNoTracking().Where(x => x.EntityType == "FixedSchedule" &&
            x.EntityId == entityId && x.Operation == CreateOperation && x.Outcome == AuditOutcome.Succeeded)
            .Select(x => x.ResultJson).SingleOrDefaultAsync(ct);
        IReadOnlyList<FixedCreationWeek> original = [];
        if (creation is not null)
        {
            try
            {
                var receipt = JsonSerializer.Deserialize<FixedCreated>(creation);
                if (receipt?.ScheduleId != data.Schedule.Id || receipt.Weeks is not { Count: 4 })
                    return Result<FixedCancellationPreview>.Fail(BookingLifecycleRules.InvalidLedger);
                original = receipt.Weeks;
            }
            catch (JsonException)
            {
                return Result<FixedCancellationPreview>.Fail(BookingLifecycleRules.InvalidLedger);
            }
        }
        return Result<FixedCancellationPreview>.Ok(new(data.Row, revision, confirmation, weeks, original));
    }

    private sealed record LockedSchedule(FixedScheduleRow Row, FixedSchedule Schedule, Booking[] Bookings);
}

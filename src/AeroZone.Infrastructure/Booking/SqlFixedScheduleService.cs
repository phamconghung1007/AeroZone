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
using static AeroZone.Infrastructure.Bookings.BookingReceipts;
using static AeroZone.Infrastructure.Bookings.SqlBookingService;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Bookings;

internal sealed partial class SqlFixedScheduleService(ManagementStore store, SqlBookingService bookings, ICurrentUser current, IClock clock,
    BookingNotifications? notifications = null)
    : IFixedScheduleService
{
    private const string CreateOperation = "CreateFixedSchedule";
    private const string CancelOperation = "CancelFixedSchedule";
    private const int PageSize = 20;
    private static readonly Error Busy = new("BKG_CONCURRENCY", "Lịch đang được xử lý. Vui lòng thử lại.");
    private static readonly Error Failed = new("BKG_UNEXPECTED", "Chưa thể lưu lịch cố định.");
    private static readonly Error Missing = new("BKG_NOT_FOUND", "Không tìm thấy lịch cố định.");
    private static readonly Error Stale = new("BKG_STALE", "Lịch hoặc số tiền hoàn đã thay đổi. Hãy kiểm tra và xác nhận lại.");
    private static readonly Error Duplicate = new("FIX_DUPLICATE", "Đã có lịch cố định còn hiệu lực trùng sân, thứ và giờ.");
    private static readonly Error AllConflict = new("FIX_ALL_CONFLICT", "Cả bốn tuần đều không thể đặt sân.");

    public async Task<Result<BookingCourt[]>> CourtsAsync(CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var actor = await ReadActorAsync(db, ct);
        return actor is null ? Result<BookingCourt[]>.Fail(Forbidden)
            : Result<BookingCourt[]>.Ok(await Courts(db, actor, null, null).ToArrayAsync(ct));
    }

    public async Task<Result<FixedSchedulePage>> ListAsync(int page, CancellationToken ct)
    {
        if (page is < 1 or > 100_000)
            return Result<FixedSchedulePage>.Fail(Invalid);
        await using var db = await store.OpenAsync(ct);
        var actor = await ReadActorAsync(db, ct);
        if (actor is null)
            return Result<FixedSchedulePage>.Fail(Forbidden);
        var query = Rows(db, actor);
        var total = await query.CountAsync(ct);
        var rows = await Rows(db, actor, page: page).ToArrayAsync(ct);
        return Result<FixedSchedulePage>.Ok(new(rows, total, page, PageSize));
    }

    public async Task<Result<FixedPlan>> PreviewAsync(FixedScheduleInput input, CancellationToken ct)
    {
        var dates = FixedScheduleRules.Occurrences(input.Slot);
        if (dates.Data is not { } times || input.Customer.CustomerId <= 0)
            return Result<FixedPlan>.Fail(dates.Error ?? Invalid);
        await using var db = await store.OpenAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            await LockConfigurationAsync(db, ct);
            var actor = await ReadActorAsync(db, ct);
            if (actor is null)
                return Result<FixedPlan>.Fail(Forbidden);
            var data = await ReadCreationDataAsync(db, actor, input, ct);
            if (data.Data is not { } context)
                return Result<FixedPlan>.Fail(data.Error!);
            var result = await EvaluateAsync(db, context, times, clock.Now, ct, locked: false);
            return result.Data is { } weeks
                ? Result<FixedPlan>.Ok(new(context.Court, weeks.Select(x => new FixedWeek(DateOnly.FromDateTime(x.Times.Start),
                    x.Times, x.Skip, x.Quote?.FinalAmount, x.Quote?.DepositAmount)).ToArray(), context.Settings))
                : Result<FixedPlan>.Fail(result.Error!);
        }
        catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsTransient(error))
        {
            return Result<FixedPlan>.Fail(Busy);
        }
    }

    public Task<Result<FixedCreated>> CreateAsync(FixedScheduleInput input, string key, Guid correlation, CancellationToken ct)
    {
        var dates = FixedScheduleRules.Occurrences(input.Slot);
        var contact = ValidateContact(input.Contact, BookingChannel.System);
        if (dates.Data is not { } times || contact.Data is not { } snapshot || input.Customer.CustomerId <= 0)
            return Task.FromResult(Result<FixedCreated>.Fail(dates.Error ?? contact.Error ?? Invalid));
        var hash = HashPayload(new { input.Slot, input.Customer.CustomerId, Contact = snapshot });
        return MutateAsync(CreateOperation, key, hash, correlation, null, async (db, actor, changes) =>
        {
            var slot = input.Slot;
            var branchId = await db.Courts.FromSqlRaw("SELECT * FROM dbo.Courts WITH (READCOMMITTEDLOCK)").AsNoTracking().Where(x => x.Id == slot.CourtId)
                .Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);
            if (branchId is not int branch || !ManagementStore.InBranch(actor, branch))
                return Result<FixedCreated>.Fail(Forbidden);

            await LockAsync(db, [ManagementStore.Resource("Branch", branch)], ct, shared: true);
            await LockAsync(db, [ManagementStore.Resource("Customer", input.Customer.CustomerId)], ct);
            await LockAsync(db, [ManagementStore.Resource("Court", slot.CourtId)], ct);
            var context = await ReadCreationDataAsync(db, actor, input, ct);
            if (context.Data is not { } data || data.Court.BranchId != branch)
                return Result<FixedCreated>.Fail(context.Error ?? Forbidden);

            var endDate = DateOnly.FromDateTime(times[^1].Start);
            var now = clock.Now;
            var today = DateOnly.FromDateTime(LocalSecond(now));
            if (await db.FixedSchedules.AnyAsync(x => x.CourtId == slot.CourtId && x.IsActive &&
                x.DayOfWeek == slot.DayOfWeek && x.StartMinute == slot.StartMinute && x.EndMinute == slot.EndMinute &&
                x.EndDate >= today && x.EndDate >= slot.StartDate && x.StartDate <= endDate, ct))
                return Result<FixedCreated>.Fail(Duplicate);

            var initial = await EvaluateAsync(db, data, times, now, ct, locked: true);
            if (initial.Data is not { } candidates)
                return Result<FixedCreated>.Fail(initial.Error!);
            var sequenceDates = candidates.Where(x => x.Quote is not null).Select(x => x.Quote!.Interval.OperatingDate).ToArray();
            if (sequenceDates.Length == 0)
                return Result<FixedCreated>.Fail(AllConflict);
            await LockAsync(db, sequenceDates.Select(SequenceResource), ct);

            now = clock.Now;
            var local = LocalSecond(now);
            if (input.Customer.LookupProof is not null &&
                await bookings.ReadCustomerAsync(db, actor, input.Customer, BookingChannel.Counter, now, ct) is null)
                return Result<FixedCreated>.Fail(Forbidden);
            var fresh = await EvaluateAsync(db, data, times, now, ct, locked: true);
            if (fresh.Data is not { } reviewed)
                return Result<FixedCreated>.Fail(fresh.Error!);
            if (reviewed.All(x => x.Quote is null))
                return Result<FixedCreated>.Fail(AllConflict);
            if (reviewed.Any(x => x.Quote is { } quote && !sequenceDates.Contains(quote.Interval.OperatingDate)))
                return Result<FixedCreated>.Fail(Busy);

            var schedule = new FixedSchedule
            {
                CourtId = slot.CourtId, CustomerId = data.Customer.Id, DayOfWeek = slot.DayOfWeek,
                StartMinute = slot.StartMinute, EndMinute = slot.EndMinute, StartDate = slot.StartDate, EndDate = endDate,
                IsActive = true, CreatedByUserId = actor.Id, CreatedAt = local
            };
            db.FixedSchedules.Add(schedule);
            await db.SaveChangesAsync(ct);
            var outcome = new List<FixedCreationWeek>(4);
            foreach (var candidate in reviewed)
            {
                var date = DateOnly.FromDateTime(candidate.Times.Start);
                if (candidate.Quote is not { } quote)
                {
                    outcome.Add(new(date, null, null, candidate.Skip!.Code));
                    continue;
                }
                var code = await AllocateCodeAsync(db, date, ct);
                if (code.Data is not { } value)
                    return Result<FixedCreated>.Fail(code.Error!);
                var booking = BuildBooking(new(slot.CourtId, candidate.Times), data.Customer.Id, actor.Id,
                    BookingChannel.System, snapshot, data.Settings, quote, value, local, BookingType.Fixed, schedule.Id);
                await InsertBookingAsync(db, booking, quote, ct);
                store.Record(db, actor, "Booking.Created", booking.Id, correlation,
                    after: new { FixedScheduleId = schedule.Id, booking.BookingCode, booking.Status, booking.StartTime, BranchId = branch }, now: local);
                outcome.Add(new(date, booking.Id, booking.BookingCode, null));
                changes.Add(new(branch, date));
            }
            return Result<FixedCreated>.Ok(new(schedule.Id, outcome));
        }, ct);
    }

    private Task<User?> ReadActorAsync(AppDbContext db, CancellationToken ct) =>
        ActorAsync(store, db, BookingChannel.Counter, LocalSecond(clock.Now), ct);

    private async Task<Result<CreationData>> ReadCreationDataAsync(AppDbContext db, User actor, FixedScheduleInput input, CancellationToken ct)
    {
        var court = await Courts(db, actor, null, input.Slot.CourtId).SingleOrDefaultAsync(ct);
        if (court is null)
            return Result<CreationData>.Fail(await MissingCounterCourtAsync(db, actor, input.Slot.CourtId, ct));
        var customer = await bookings.ReadCustomerAsync(db, actor, input.Customer, BookingChannel.Counter, clock.Now, ct);
        if (customer is null)
            return Result<CreationData>.Fail(Forbidden);
        var settings = await SettingsAsync(db, ct);
        return settings is null ? Result<CreationData>.Fail(InvalidSettings) : Result<CreationData>.Ok(new(court, customer, settings));
    }

    private static async Task<Result<Candidate[]>> EvaluateAsync(AppDbContext db, CreationData data, BookingTimes[] times,
        DateTimeOffset now, CancellationToken ct, bool locked)
    {
        var results = new List<Candidate>(4);
        foreach (var time in times)
        {
            var result = await QuoteAsync(db, new(data.Court.Id, time), data.Court, data.Customer, data.Settings,
                now, BookingChannel.System, ct, courtWriteLockHeld: locked);
            if (!result.IsSuccess && result.Error.Code is not ("BKG_OVERLAP" or "BKG_GAP_30" or "BKG_PAST" or "BKG_DURATION_MAX"))
                return Result<Candidate[]>.Fail(result.Error);
            results.Add(new(time, result.Data?.Quote, result.Error));
        }
        return Result<Candidate[]>.Ok(results.ToArray());
    }

    private async Task<Result<T>> MutateAsync<T>(string operation, string key, string hash, Guid correlation, int? target,
        Func<AppDbContext, User, List<ScheduleChange>, Task<Result<T>>> mutate, CancellationToken ct) where T : class
    {
        if (!BookingRequest.IsValidKey(key) || correlation == Guid.Empty)
            return Result<T>.Fail(Invalid);
        if (current.Identity is not { Role: Role.Admin or Role.Manager or Role.Staff } identity ||
            string.IsNullOrEmpty(current.SessionBinding))
            return Result<T>.Fail(Forbidden);
        var scope = ReceiptScope.Create(identity.Id, key, hash, operation);
        for (var retry = 0; ; retry++)
        {
            var committing = false;
            var changes = new List<ScheduleChange>(4);
            try
            {
                await using var db = await store.OpenAsync(ct);
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                if (operation == CreateOperation)
                    await LockConfigurationAsync(db, ct);
                await LockAsync(db, [scope.Resource, ManagementStore.Resource("User", identity.Id)], ct);
                var actor = await ReadActorAsync(db, ct);
                if (actor is null)
                    return Result<T>.Fail(Forbidden);
                if (await ReplayAsync<T>(db, actor, scope, target, ct) is { } replay)
                    return replay;
                var result = await mutate(db, actor, changes);
                if (!result.IsSuccess)
                    return result;
                var facts = result.Data ?? throw new InvalidOperationException("Missing fixed schedule result.");
                var id = ScheduleId(facts);
                var audit = store.Record(db, actor, operation == CreateOperation ? "FixedSchedule.Created" : "FixedSchedule.Cancelled",
                    id, correlation, after: facts, now: LocalSecond(clock.Now));
                scope.AttachResult(audit, facts);
                await db.SaveChangesAsync(ct);
                committing = true;
                await tx.CommitAsync(ct);
                await tx.DisposeAsync();
                if (notifications is not null)
                    await notifications.PublishAsync(changes);
                return result;
            }
            catch (Exception error) when (committing && (BookingSqlFailures.IsUncertainCommit(error) || error is OperationCanceledException) ||
                !ct.IsCancellationRequested && BookingSqlFailures.IsReceiptDuplicate(error))
            {
                if (ct.IsCancellationRequested && notifications is null)
                    ct.ThrowIfCancellationRequested();
                using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var recovered = await RecoverAsync<T>(scope, target, ct.IsCancellationRequested ? recovery.Token : ct);
                if (committing && recovered.IsSuccess && notifications is not null)
                    await notifications.PublishAsync(changes);
                ct.ThrowIfCancellationRequested();
                return recovered;
            }
            catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
            {
                if (!BookingSqlFailures.IsTransient(error))
                    return Result<T>.Fail(Failed);
                if (retry == BookingSqlFailures.MaximumRetries)
                    return Result<T>.Fail(Busy);
                await Task.Delay(BookingSqlFailures.Backoff(retry), ct);
            }
        }
    }

    private async Task<Result<T>> RecoverAsync<T>(ReceiptScope scope, int? target, CancellationToken ct) where T : class
    {
        for (var retry = 0; ; retry++)
        {
            try
            {
                await using var db = await store.OpenAsync(ct);
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var identity = current.Identity;
                if (identity is null)
                    return Result<T>.Fail(Forbidden);
                await LockAsync(db, [scope.Resource, ManagementStore.Resource("User", identity.Id)], ct);
                var actor = await ReadActorAsync(db, ct);
                return actor is null ? Result<T>.Fail(Forbidden)
                    : await ReplayAsync<T>(db, actor, scope, target, ct) ?? Result<T>.Fail(OutcomeUnknown);
            }
            catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
            {
                if (!BookingSqlFailures.IsTransient(error) || retry == BookingSqlFailures.MaximumRecoveryRetries)
                    return Result<T>.Fail(OutcomeUnknown);
                await Task.Delay(BookingSqlFailures.Backoff(retry), ct);
            }
        }
    }

    public Task<Result<FixedCreated>> RecoverCreationAsync(string key, CancellationToken ct) =>
        RecoverByKeyAsync<FixedCreated>(CreateOperation, null, key, ct);

    public Task<Result<FixedCancelled>> RecoverCancellationAsync(int id, string key, CancellationToken ct) =>
        RecoverByKeyAsync<FixedCancelled>(CancelOperation, id, key, ct);

    private Task<Result<T>> RecoverByKeyAsync<T>(string operation, int? id, string key, CancellationToken ct) where T : class
    {
        if (!BookingRequest.IsValidKey(key) || id is <= 0)
            return Task.FromResult(Result<T>.Fail(Invalid));
        return current.Identity is { Role: Role.Admin or Role.Manager or Role.Staff } identity
            ? RecoverAsync<T>(ReceiptScope.Create(identity.Id, key, "", operation), id, ct)
            : Task.FromResult(Result<T>.Fail(Forbidden));
    }

    private static async Task<Result<T>?> ReplayAsync<T>(AppDbContext db, User actor, ReceiptScope scope, int? target,
        CancellationToken ct) where T : class
    {
        var receipt = await ReadAsync(db, scope, ct);
        if (receipt is null)
            return null;
        if (receipt.UserId != actor.Id || receipt.Outcome != AuditOutcome.Succeeded || receipt.EntityType != "FixedSchedule" ||
            !int.TryParse(receipt.EntityId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
            return Result<T>.Fail(InvalidReceipt);
        if (!await Rows(db, actor, id).AnyAsync(ct))
            return Result<T>.Fail(Forbidden);
        if (target is not null && target != id || scope.Hash.Length != 0 && !string.Equals(receipt.RequestHash, scope.Hash, StringComparison.Ordinal))
            return Result<T>.Fail(Conflict);
        try
        {
            var facts = receipt.ResultJson is { Length: > 0 and <= 4000 } json ? JsonSerializer.Deserialize<T>(json) : null;
            if (facts is null || ScheduleId(facts) != id)
                return Result<T>.Fail(InvalidReceipt);
            return Result<T>.Ok((T)(object)(facts switch
            {
                FixedCreated created => (object)(created with { IsReplay = true }),
                FixedCancelled cancelled => cancelled with { IsReplay = true },
                _ => throw new InvalidOperationException("Unexpected fixed schedule receipt.")
            }));
        }
        catch (JsonException)
        {
            return Result<T>.Fail(InvalidReceipt);
        }
    }

    private static int ScheduleId<T>(T facts) => facts switch
    {
        FixedCreated created => created.ScheduleId,
        FixedCancelled cancelled => cancelled.ScheduleId,
        _ => 0
    };

    private static IQueryable<FixedScheduleRow> Rows(AppDbContext db, User actor, int? id = null, int? page = null)
    {
        var query =
            from schedule in db.FixedSchedules.AsNoTracking()
            join court in db.Courts.AsNoTracking() on schedule.CourtId equals court.Id
            join branch in db.Branches.AsNoTracking() on court.BranchId equals branch.Id
            join customer in db.Customers.AsNoTracking() on schedule.CustomerId equals customer.Id
            where (id == null || schedule.Id == id) && (actor.Role == Role.Admin || branch.Id == actor.BranchId)
            select new { schedule, court, branch, customer };
        if (page is int currentPage)
            query = query.OrderByDescending(x => x.schedule.StartDate).ThenByDescending(x => x.schedule.Id)
                .Skip((currentPage - 1) * PageSize).Take(PageSize);
        return query.Select(x => new FixedScheduleRow(x.schedule.Id, x.court.Id, x.court.Name, x.branch.Id, x.branch.Name,
            x.customer.FullName, x.schedule.DayOfWeek, x.schedule.StartMinute, x.schedule.EndMinute,
            x.schedule.StartDate, x.schedule.EndDate, x.schedule.IsActive, db.Bookings.Count(b => b.FixedScheduleId == x.schedule.Id)));
    }

    private sealed record CreationData(BookingCourt Court, Customer Customer, SettingsSnapshot Settings);
    private sealed record Candidate(BookingTimes Times, BookingPriceQuote? Quote, Error? Skip);
}

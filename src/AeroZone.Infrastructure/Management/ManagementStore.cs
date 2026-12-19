using System.Data;
using System.Globalization;
using System.Text.Json;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Bookings;
using AeroZone.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Management;

internal sealed class ManagementStore(IDbContextFactory<AppDbContext> contexts, ICurrentUser current, IClock clock,
    BookingNotifications? notifications = null) : IManagementFailureAudit
{
    internal static readonly Error Forbidden = new("MANAGE_FORBIDDEN", "Bạn không có quyền trong phạm vi này.");
    internal static readonly Error Invalid = new("MANAGE_INVALID", "Dữ liệu biểu mẫu không hợp lệ.");
    internal static readonly Error Missing = new("MANAGE_NOT_FOUND", "Không tìm thấy bản ghi.");
    internal static readonly Error Conflict = new("MANAGE_STALE", "Bản ghi đã thay đổi. Hãy mở lại biểu mẫu.");
    internal static readonly Error Duplicate = new("MANAGE_DUPLICATE", "Định danh đã được sử dụng.");
    internal static readonly Error Repeated = new("MANAGE_REPEATED", "Yêu cầu đã được xử lý. Hãy mở lại trang.");
    internal static readonly Error WriteUnavailable = new("MANAGE_WRITE_UNAVAILABLE", "Chưa lưu được thay đổi. Vui lòng thử lại.");

    internal DateTime Now => clock.Now.DateTime;
    internal DateTimeOffset Instant => clock.Now;
    internal Task<AppDbContext> OpenAsync(CancellationToken ct) => contexts.CreateDbContextAsync(ct);

    internal sealed record OnlineOwner(User Actor, Customer Customer, BookingCourt? Court, SettingsSnapshot? Settings);

    internal async Task<OnlineOwner?> ReadOnlineOwnerAsync(AppDbContext db, DateTime now, CancellationToken ct,
        int? courtId = null, bool includeSettings = false)
    {
        if (current.Identity is not { Role: Role.Customer } identity) return null;
        var owners = from actor in db.Users.AsNoTracking()
            join customer in BookingReads.OwnedCustomer(db, identity.Id) on actor.Id equals customer.UserId
            where actor.Id == identity.Id
            select new { actor, customer };
        var court = BookingReads.Courts(db, null, courtId);
        if (includeSettings)
        {
            var quote = await owners.Select(x => new
            {
                x.actor, x.customer,
                Court = (from c in db.Courts.AsNoTracking()
                         join b in db.Branches.AsNoTracking() on c.BranchId equals b.Id
                         where c.IsActive && b.IsActive && (courtId == null || c.Id == courtId) && x.actor.Id == identity.Id
                         orderby c.Name, c.Id
                         select new BookingCourt(c.Id, c.Name, c.CourtType, b.Id, b.Name)).FirstOrDefault(),
                Settings = db.SystemSettings.AsNoTracking().OrderBy(s => s.Key).Select(s => new { s.Key, s.Value }).ToArray()
            }).SingleOrDefaultAsync(ct);
            return quote is not null && IsAllowed(quote.actor, false, Role.Customer, now)
                ? new(quote.actor, quote.customer, quote.Court,
                    SystemSettingRules.Parse(quote.Settings.ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal)))
                : null;
        }
        var owner = courtId.HasValue
            ? await owners.Select(x => new OnlineOwner(x.actor, x.customer, court.FirstOrDefault(), null)).SingleOrDefaultAsync(ct)
            : await owners.Select(x => new OnlineOwner(x.actor, x.customer, null, null)).SingleOrDefaultAsync(ct);
        return owner is not null && IsAllowed(owner.Actor, false, Role.Customer, now) ? owner : null;
    }

    internal sealed record CounterPreviewOwner(User Actor, BookingCourt? Court, SettingsSnapshot? Settings);

    internal async Task<CounterPreviewOwner?> ReadCounterPreviewAsync(AppDbContext db, int courtId, DateTime now,
        CancellationToken ct)
    {
        if (current.Identity is not { Role: Role.Admin or Role.Manager or Role.Staff } identity) return null;

        var row = await db.Users.AsNoTracking().Where(actor => actor.Id == identity.Id)
            .Select(actor => new
            {
                Actor = actor,
                Court = (from court in db.Courts.AsNoTracking()
                         join branch in db.Branches.AsNoTracking() on court.BranchId equals branch.Id
                         where court.Id == courtId && court.IsActive && branch.IsActive &&
                             (actor.Role == Role.Admin || court.BranchId == actor.BranchId)
                         select new BookingCourt(court.Id, court.Name, court.CourtType, branch.Id, branch.Name)).FirstOrDefault(),
                Settings = db.SystemSettings.AsNoTracking().OrderBy(s => s.Key).Select(s => new { s.Key, s.Value }).ToArray()
            }).SingleOrDefaultAsync(ct);
        return row is not null && IsAllowed(row.Actor, false, Role.Staff, now)
            ? new(row.Actor, row.Court,
                SystemSettingRules.Parse(row.Settings.ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal)))
            : null;
    }

    internal async Task<User?> ReadActorAsync(AppDbContext db, bool adminOnly, CancellationToken ct, Role? additionalRole = null,
        DateTime? now = null)
    {
        if (current.Identity is not { } identity)
            return null;
        var actor = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == identity.Id, ct);
        return IsAllowed(actor, adminOnly, additionalRole, now) ? actor : null;
    }

    internal async Task<User?> ReadOperationsActorAsync(AppDbContext db, CurrentUserIdentity identity, string stamp, CancellationToken ct)
    {
        var actor = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == identity.Id, ct);
        return IsAllowed(actor, identity, stamp, false, Role.Staff) ? actor : null;
    }

    private bool IsAllowed(User? actor, bool adminOnly, Role? additionalRole = null, DateTime? now = null) =>
        current.Identity is { } identity && current.SecurityStamp is { } stamp && IsAllowed(actor, identity, stamp, adminOnly, additionalRole, now);

    private bool IsAllowed(User? actor, CurrentUserIdentity identity, string stamp, bool adminOnly, Role? additionalRole = null, DateTime? now = null) =>
        actor is { IsActive: true, MustChangePassword: false } &&
        actor.Id == identity.Id && actor.Username == identity.Username && actor.Role == identity.Role && actor.BranchId == identity.BranchId &&
        actor.SecurityStamp == stamp && actor.LockoutEnd.GetValueOrDefault() <= (now ?? Now) &&
        (actor.Role == Role.Admin || !adminOnly && actor.Role == Role.Manager || actor.Role == additionalRole);

    public async Task RecordBoundaryAsync(string action, int? target, Guid correlation, bool denied, CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        var key = correlation.ToString("N");
        if (await db.AuditLogs.AnyAsync(x => x.CorrelationId == key && x.Outcome != AuditOutcome.Succeeded, ct))
            return;
        await RecordFailureAsync(db, action, target, correlation, denied ? Forbidden : Invalid, ct);
    }

    internal async Task<Result<T>> RejectInvalidAsync<T>(string action, int? target, Guid correlation, CancellationToken ct, Error? error = null)
    {
        await using var db = await OpenAsync(ct);
        await RecordFailureAsync(db, action, target, correlation, error ?? Invalid, ct);
        return Result<T>.Fail(error ?? Invalid);
    }

    private async Task RecordFailureAsync(AppDbContext db, string action, int? target, Guid correlation, Error error, CancellationToken ct)
    {
        var actor = current.Identity is { } identity
            ? await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == identity.Id, ct) : null;
        Record(db, actor, action, target, correlation, after: new { Reason = error.Code },
            outcome: error == Forbidden ? AuditOutcome.Denied : AuditOutcome.Failed);
        await db.SaveChangesAsync(ct);
    }

    internal async Task<Result<T>> ChangeAsync<T>(string action, int? target, Guid correlation, bool adminOnly,
        IEnumerable<string> leadingLocks, int? targetUserId, Func<AppDbContext, User, User?, Task<Result<T>>> useCase,
        CancellationToken ct, Role? additionalRole = null, string? sharedConfiguration = null,
        IsolationLevel isolation = IsolationLevel.ReadCommitted, bool handleWriteFailure = false,
        Func<T, ScheduleChange?>? scheduleChange = null)
    {
        User? auditActor = null;
        Result<T> result;
        try
        {
            result = await RetryAsync(async () =>
            {
                await using var db = await OpenAsync(ct);
                await using var transaction = await db.Database.BeginTransactionAsync(isolation, ct);
                if (sharedConfiguration is not null)
                    await LockAsync(db, [sharedConfiguration], ct, shared: true);
                await LockAsync(db, leadingLocks, ct);
                var actorId = current.Identity?.Id;
                foreach (var id in new[] { actorId, targetUserId }.OfType<int>().Distinct().Order())
                    await LockUserAsync(db, id, ct);
                auditActor = actorId is int idToFind ? await db.Users.FindAsync([idToFind], ct) : null;
                if (!IsAllowed(auditActor, adminOnly, additionalRole))
                    return Result<T>.Fail(Forbidden);
                var targetUser = targetUserId is int userId ? await db.Users.FindAsync([userId], ct) : null;
                var changed = await useCase(db, auditActor!, targetUser);
                if (changed.IsSuccess)
                {
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                }
                return changed;
            }, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            result = Result<T>.Fail(Conflict);
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            result = Result<T>.Fail(Duplicate);
        }
        catch (Exception error) when (handleWriteFailure && error is DbUpdateException or SqlException)
        {
            result = Result<T>.Fail(WriteUnavailable);
        }
        if (notifications is not null && result.IsSuccess && scheduleChange?.Invoke(result.Data!) is { } change)
            await notifications.PublishAsync([change]);
        if (!result.IsSuccess)
        {
            await using var db = await OpenAsync(ct);
            Record(db, auditActor, action, target, correlation, after: new { Reason = result.Error.Code },
                outcome: result.Error == Forbidden ? AuditOutcome.Denied : AuditOutcome.Failed);
            await db.SaveChangesAsync(ct);
        }
        return result;
    }

    internal AuditLog Record(AppDbContext db, User? actor, string action, int? id, Guid correlation,
        object? before = null, object? after = null, AuditOutcome outcome = AuditOutcome.Succeeded, DateTime? now = null)
    {
        var audit = new AuditLog
        {
            UserId = actor?.Id, Username = actor?.Username ?? "Guest", ActorRole = actor?.Role.ToString() ?? "Guest",
            ActorBranchId = actor?.BranchId, Action = action, EntityType = action.Split('.')[0],
            EntityId = id?.ToString(CultureInfo.InvariantCulture), Outcome = outcome,
            OldValues = before is null ? null : JsonSerializer.Serialize(before),
            NewValues = after is null ? null : JsonSerializer.Serialize(after),
            IpAddress = current.IpAddress,
            CorrelationId = correlation.ToString("N"), CreatedAt = now ?? Now
        };
        db.AuditLogs.Add(audit);
        return audit;
    }

    internal static string Resource(string entity, int id) =>
        $"AeroZone:{entity}:{id.ToString(CultureInfo.InvariantCulture)}";

    internal static async Task LockBranchesAsync(AppDbContext db, IEnumerable<int> ids, CancellationToken ct)
    {
        foreach (var id in ids.Distinct().Order())
            await LockAsync(db, [Resource("Branch", id)], ct);
    }

    internal static bool SameVersion(byte[] currentVersion, byte[]? expected) =>
        expected is { Length: 8 } && currentVersion.AsSpan().SequenceEqual(expected);

    internal static bool InBranch(User actor, int branchId) => actor.Role == Role.Admin || actor.BranchId == branchId;

    internal static string Clean(string? value) => (value ?? string.Empty).Trim().Normalize();

    internal static bool ValidText(string value, int max) =>
        value.Length > 0 && value.Length <= max && !value.Any(char.IsControl);

    internal static async Task<ManagementPage<T>> PageAsync<T>(IQueryable<T> query, int requested,
        IReadOnlyList<BranchChoice> branches, CancellationToken ct)
    {
        var count = await query.CountAsync(ct);
        var size = ManagementPage<T>.Size;
        var page = Math.Clamp(requested, 1, Math.Max(1, (count + size - 1) / size));
        var rows = await query.Skip((page - 1) * size).Take(size).ToArrayAsync(ct);
        return new(rows, page, count, branches);
    }

    internal static async Task<BranchChoice[]> ChoicesAsync(AppDbContext db, User actor, CancellationToken ct) =>
        await db.Branches.AsNoTracking().Where(x => actor.Role == Role.Admin || x.Id == actor.BranchId)
            .OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new BranchChoice(x.Id, x.Name, x.IsActive)).ToArrayAsync(ct);

    internal static IQueryable<Booking> OpenBookings(AppDbContext db) => db.Bookings.Where(x =>
        x.Status == BookingStatus.Pending || x.Status == BookingStatus.Confirmed || x.Status == BookingStatus.CheckedIn);
}

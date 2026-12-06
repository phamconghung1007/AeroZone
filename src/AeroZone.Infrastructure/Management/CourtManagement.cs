using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Management.ManagementStore;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Management;

internal sealed class CourtManagement(ManagementStore store) : ICourtManagement, IAvailableCourts
{
    private static readonly Error InactiveBranch = new("MANAGE_BRANCH_INACTIVE", "Chi nhánh đang tạm ngưng.");

    public async Task<Result<ManagementPage<CourtRow>>> ListAsync(ManagementFilter filter, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var actor = await store.ReadActorAsync(db, false, ct);
        if (actor is null || filter.BranchId is int branch && !InBranch(actor, branch))
            return Result<ManagementPage<CourtRow>>.Fail(Forbidden);
        var search = Clean(filter.Search);
        var rows = db.Courts.AsNoTracking().Where(x => (actor.Role == Role.Admin || x.BranchId == actor.BranchId) &&
            (filter.BranchId == null || x.BranchId == filter.BranchId) &&
            (filter.CourtType == null || x.CourtType == filter.CourtType) && (filter.Active == null || x.IsActive == filter.Active) &&
            (search == "" || x.Name.Contains(search)));
        var ordered = filter.Sort switch
        {
            "name-desc" => rows.OrderByDescending(x => x.Name),
            "branch" => rows.OrderBy(x => db.Branches.Where(b => b.Id == x.BranchId).Select(b => b.Name).FirstOrDefault()).ThenBy(x => x.Name),
            _ => rows.OrderBy(x => x.Name)
        };
        return Result<ManagementPage<CourtRow>>.Ok(
            await PageAsync(Project(db, ordered.ThenBy(x => x.Id)), filter.Page, await ChoicesAsync(db, actor, ct), ct));
    }

    public async Task<Result<CourtRow>> FindAsync(int id, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var actor = await store.ReadActorAsync(db, false, ct);
        if (actor is null)
            return Result<CourtRow>.Fail(Forbidden);
        var row = await Project(db, db.Courts.AsNoTracking().Where(x => x.Id == id)).SingleOrDefaultAsync(ct);
        return row is null ? Result<CourtRow>.Fail(Missing) :
            InBranch(actor, row.BranchId) ? Result<CourtRow>.Ok(row) : Result<CourtRow>.Fail(Forbidden);
    }

    public Task<Result<int>> SaveAsync(int? id, CourtInput input, byte[]? version, Guid correlation, CancellationToken ct)
    {
        var name = Clean(input.Name);
        if (!ValidText(name, 80) || !Enum.IsDefined(input.Type) || input.BranchId <= 0)
            return store.RejectInvalidAsync<int>(id is null ? "Court.Created" : "Court.Updated", id, correlation, ct);
        var action = id is null ? "Court.Created" : "Court.Updated";
        return store.ChangeAsync(action, id, correlation, false, [], null, async (db, actor, _) =>
        {
            if (!InBranch(actor, input.BranchId))
                return Result<int>.Fail(Forbidden);
            var branchId = input.BranchId;
            if (id is int courtId)
            {
                var actual = await db.Courts.Where(x => x.Id == courtId).Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);
                if (actual is null)
                    return Result<int>.Fail(Missing);
                if (!InBranch(actor, actual.Value))
                    return Result<int>.Fail(Forbidden);
                if (actual != branchId)
                    return Result<int>.Fail(new("MANAGE_COURT_IMMUTABLE", "Sân đã tạo giữ nguyên chi nhánh."));
            }
            await LockBranchesAsync(db, [branchId], ct);
            var branch = await db.Branches.FindAsync([branchId], ct);
            if (branch is null)
                return Result<int>.Fail(Missing);
            Court row;
            if (id is int existing)
            {
                await LockAsync(db, [Resource("Court", existing)], ct);
                row = (await db.Courts.FindAsync([existing], ct))!;
                if (row is null || row.BranchId != branchId)
                    return Result<int>.Fail(Conflict);
                if (!SameVersion(row.RowVersion, version))
                    return Result<int>.Fail(Conflict);
                if (row.IsActive && !input.IsActive && await BlockerAsync(db, existing, ct) is { } blocker)
                    return Result<int>.Fail(blocker);
            }
            else
            {
                row = new Court { BranchId = branchId, CreatedAt = store.Now };
                db.Courts.Add(row);
            }
            if (!branch.IsActive && (id is null || input.IsActive && !row.IsActive))
                return Result<int>.Fail(InactiveBranch);
            if (await db.Courts.AnyAsync(x => x.BranchId == branchId && x.Name == name && (id == null || x.Id != id), ct))
                return Result<int>.Fail(Duplicate);
            var before = id is null ? null : Snapshot(row);
            var auditAction = id is not null && row.IsActive != input.IsActive
                ? (input.IsActive ? "Court.Activated" : "Court.Deactivated") : action;
            row.Name = name;
            row.CourtType = input.Type;
            row.IsActive = input.IsActive;
            if (id is null)
                await db.SaveChangesAsync(ct);
            store.Record(db, actor, auditAction, row.Id, correlation, before, Snapshot(row));
            return Result<int>.Ok(row.Id);
        }, ct, scheduleChange: _ => new(input.BranchId, null));
    }

    public Task<Result<int>> SetActiveAsync(int id, bool active, byte[] version, Guid correlation, CancellationToken ct)
    {
        var action = active ? "Court.Activated" : "Court.Deactivated";
        int? changedBranch = null;
        return store.ChangeAsync(action, id, correlation, false, [], null, async (db, actor, _) =>
        {
            var branchId = await db.Courts.Where(x => x.Id == id).Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);
            if (branchId is null)
                return Result<int>.Fail(Missing);
            if (!InBranch(actor, branchId.Value))
                return Result<int>.Fail(Forbidden);
            await LockBranchesAsync(db, [branchId.Value], ct);
            await LockAsync(db, [Resource("Court", id)], ct);
            var row = await db.Courts.FindAsync([id], ct);
            if (row is null || row.BranchId != branchId || !SameVersion(row.RowVersion, version))
                return Result<int>.Fail(Conflict);
            if (row.IsActive == active)
                return Result<int>.Ok(id);
            if (active && !await db.Branches.AnyAsync(x => x.Id == branchId && x.IsActive, ct))
                return Result<int>.Fail(InactiveBranch);
            if (!active && await BlockerAsync(db, id, ct) is { } blocker)
                return Result<int>.Fail(blocker);
            var before = Snapshot(row);
            row.IsActive = active;
            store.Record(db, actor, action, id, correlation, before, Snapshot(row));
            changedBranch = row.BranchId;
            return Result<int>.Ok(id);
        }, ct, scheduleChange: _ => changedBranch is int branch ? new(branch, null) : null);
    }

    public async Task<IReadOnlyList<CourtRow>> ListAsync(int branchId, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        var courts = db.Courts.AsNoTracking().Where(x => x.BranchId == branchId && x.IsActive &&
            db.Branches.Any(b => b.Id == branchId && b.IsActive));
        return await Project(db, courts.OrderBy(x => x.Name).ThenBy(x => x.Id)).ToArrayAsync(ct);
    }

    private static IQueryable<CourtRow> Project(AppDbContext db, IQueryable<Court> courts) =>
        courts.Select(x => new CourtRow(x.Id, x.BranchId,
            db.Branches.Where(b => b.Id == x.BranchId).Select(b => b.Name).FirstOrDefault()!,
            x.Name, x.CourtType, x.IsActive, db.Branches.Any(b => b.Id == x.BranchId && b.IsActive), x.RowVersion));

    private static object Snapshot(Court row) => new { row.BranchId, row.Name, CourtType = row.CourtType.ToString(), row.IsActive };

    private static async Task<Error?> BlockerAsync(AppDbContext db, int id, CancellationToken ct)
    {
        if (await OpenBookings(db).AnyAsync(x => x.CourtId == id, ct))
            return new("MANAGE_OPEN_BOOKINGS", "Sân còn đơn chờ, đã xác nhận hoặc đang chơi.");
        return await db.FixedSchedules.AnyAsync(x => x.CourtId == id && x.IsActive, ct)
            ? new("MANAGE_FIXED_SCHEDULE", "Sân còn lịch cố định đang hoạt động.") : null;
    }
}

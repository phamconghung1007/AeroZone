using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Management.ManagementStore;

namespace AeroZone.Infrastructure.Management;

internal sealed class TierAdministration(ManagementStore store) : ITierAdministration
{
    private static readonly Error Invariant = new("TIER_INVARIANT", "Phải có đúng một hạng gốc và chiết khấu tăng hoặc giữ nguyên theo ngưỡng.");
    private static readonly Error Referenced = new("TIER_REFERENCED", "Hạng gốc hoặc hạng đang được khách hàng sử dụng không thể xóa.");

    public async Task<Result<IReadOnlyList<TierRow>>> ListAsync(CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        return await store.ReadActorAsync(db, true, ct) is null
            ? Result<IReadOnlyList<TierRow>>.Fail(Forbidden)
            : Result<IReadOnlyList<TierRow>>.Ok(await RowsAsync(db, ct));
    }

    internal static Task<TierRow[]> RowsAsync(AppDbContext db, CancellationToken ct) =>
        db.MembershipTiers.AsNoTracking().OrderBy(x => x.MinPoints).ThenBy(x => x.Id)
            .Select(x => new TierRow(x.Id, x.Name, x.MinPoints, x.DiscountPercent, x.Description,
                db.Customers.Any(c => c.MembershipTierId == x.Id), x.RowVersion)).ToArrayAsync(ct);

    public Task<Result<int>> SaveAsync(int? id, TierInput input, byte[]? version, Guid correlation, CancellationToken ct)
    {
        var action = id is null ? "MembershipTier.Created" : "MembershipTier.Updated";
        var name = Clean(input.Name);
        var desc = Clean(input.Description);
        if (!ValidText(name, 50) || (desc.Length != 0 && !ValidText(desc, 250)) || input.MinPoints < 0 ||
            input.DiscountPercent is < 0 or > 100 || decimal.Round(input.DiscountPercent, 2) != input.DiscountPercent)
            return store.RejectInvalidAsync<int>(action, id, correlation, ct);
        return store.ChangeAsync(action, id, correlation, true, [SystemConfigurationLocks.Tiers], null,
            async (db, actor, _) =>
            {
                var tiers = await db.MembershipTiers.ToArrayAsync(ct);
                var row = id is null ? new MembershipTier() : tiers.SingleOrDefault(x => x.Id == id);
                if (row is null)
                    return Result<int>.Fail(Missing);
                if (id is not null && !SameVersion(row.RowVersion, version))
                    return Result<int>.Fail(Conflict);
                if (id is not null && row.MinPoints == 0 && input.MinPoints != 0)
                    return Result<int>.Fail(Invariant);
                if (tiers.Any(x => x.Id != id && x.MinPoints == input.MinPoints) ||
                    await db.MembershipTiers.AnyAsync(x => x.Id != id && x.Name == name, ct))
                    return Result<int>.Fail(Duplicate);
                var before = id is null ? null : Snapshot(row);
                row.Name = name;
                row.MinPoints = input.MinPoints;
                row.DiscountPercent = input.DiscountPercent;
                row.Description = desc.Length == 0 ? null : desc;
                if (id is null)
                    db.MembershipTiers.Add(row);
                if (!ValidSet(id is null ? tiers.Append(row) : tiers))
                    return Result<int>.Fail(Invariant);
                if (id is null)
                    await db.SaveChangesAsync(ct);
                store.Record(db, actor, action, row.Id, correlation, before, Snapshot(row));
                return Result<int>.Ok(row.Id);
            }, ct);
    }

    public Task<Result<int>> DeleteAsync(int id, byte[] version, Guid correlation, CancellationToken ct) =>
        store.ChangeAsync("MembershipTier.Deleted", id, correlation, true, [SystemConfigurationLocks.Tiers], null,
            async (db, actor, _) =>
            {
                var tiers = await db.MembershipTiers.ToArrayAsync(ct);
                var row = tiers.SingleOrDefault(x => x.Id == id);
                if (row is null)
                    return Result<int>.Fail(Missing);
                if (!SameVersion(row.RowVersion, version))
                    return Result<int>.Fail(Conflict);
                if (row.MinPoints == 0 || await db.Customers.AnyAsync(x => x.MembershipTierId == id, ct))
                    return Result<int>.Fail(Referenced);
                if (!ValidSet(tiers.Where(x => x.Id != id)))
                    return Result<int>.Fail(Invariant);
                db.MembershipTiers.Remove(row);
                store.Record(db, actor, "MembershipTier.Deleted", id, correlation, Snapshot(row));
                return Result<int>.Ok(id);
            }, ct);

    internal static bool ValidSet(IEnumerable<MembershipTier> tiers)
    {
        var ordered = tiers.OrderBy(x => x.MinPoints).ToArray();
        return ordered.Count(x => x.MinPoints == 0) == 1 && ordered.All(x => x.MinPoints >= 0 && x.DiscountPercent is >= 0 and <= 100) &&
            ordered.Zip(ordered.Skip(1)).All(x => x.First.MinPoints < x.Second.MinPoints && x.First.DiscountPercent <= x.Second.DiscountPercent);
    }

    private static object Snapshot(MembershipTier row) => new { row.Name, row.MinPoints, row.DiscountPercent, row.Description };
}

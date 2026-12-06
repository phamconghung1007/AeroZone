using System.Linq.Expressions;
using System.Text.Json;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Management.ManagementStore;

namespace AeroZone.Infrastructure.Management;

internal sealed class AuditAdministration(ManagementStore store) : IAuditAdministration
{
    private static readonly Expression<Func<AuditLog, AuditRow>> Project = row => new(row.Id, row.CreatedAt,
        row.Username, row.ActorRole, row.ActorBranchId, row.Action, row.EntityType, row.EntityId, row.Outcome, row.CorrelationId);

    public async Task<Result<ManagementPage<AuditRow>>> ListAsync(AuditFilter filter, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        if (await store.ReadActorAsync(db, true, ct) is null)
            return Result<ManagementPage<AuditRow>>.Fail(Forbidden);
        if (filter.Page is < 1 or > int.MaxValue / ManagementPage<AuditRow>.Size || filter.From > filter.Through ||
            filter.Through == DateOnly.MaxValue || filter.BranchId is <= 0 || filter.Actor?.Length > 30 ||
            filter.Action?.Length > 80 || filter.CorrelationId?.Length > 64 || filter.EntityId?.Length > 80 ||
            filter.ActorRole is not (null or "Admin" or "Manager" or "Staff" or "Customer" or "System" or "Guest") ||
            filter.Outcome is { } outcome && !Enum.IsDefined(outcome))
            return Result<ManagementPage<AuditRow>>.Fail(Invalid);

        var rows = db.AuditLogs.AsNoTracking();
        if (filter.From is { } from) rows = rows.Where(x => x.CreatedAt >= from.ToDateTime(TimeOnly.MinValue));
        if (filter.Through is { } through) rows = rows.Where(x => x.CreatedAt < through.AddDays(1).ToDateTime(TimeOnly.MinValue));
        if (filter.Actor is { } actor) rows = rows.Where(x => x.Username == actor);
        if (filter.ActorRole is { } role) rows = rows.Where(x => x.ActorRole == role);
        if (filter.BranchId is { } branch) rows = rows.Where(x => x.ActorBranchId == branch);
        if (filter.Action is { } action) rows = rows.Where(x => x.Action == action);
        if (filter.Outcome is { } selected) rows = rows.Where(x => x.Outcome == selected);
        if (filter.CorrelationId is { } correlation) rows = rows.Where(x => x.CorrelationId == correlation);
        if (filter.EntityId is { } entity) rows = rows.Where(x => x.EntityId == entity);
        var total = await rows.CountAsync(ct);
        var page = Math.Min(filter.Page, Math.Max(1, (int)Math.Ceiling(total / 20d)));
        var entries = await rows.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * ManagementPage<AuditRow>.Size).Take(ManagementPage<AuditRow>.Size)
            .Select(Project).ToArrayAsync(ct);
        return Result<ManagementPage<AuditRow>>.Ok(new(entries, page, total, []));
    }

    public async Task<Result<AuditDetail>> FindAsync(long id, CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        if (await store.ReadActorAsync(db, true, ct) is null)
            return Result<AuditDetail>.Fail(Forbidden);
        var item = await db.AuditLogs.AsNoTracking().Where(x => x.Id == id).Select(x => new
        {
            Row = new AuditRow(x.Id, x.CreatedAt, x.Username, x.ActorRole, x.ActorBranchId, x.Action, x.EntityType, x.EntityId, x.Outcome, x.CorrelationId),
            Before = x.OldValues == null ? null : x.OldValues.Substring(0, 8192),
            After = x.NewValues == null ? null : x.NewValues.Substring(0, 8192)
        }).SingleOrDefaultAsync(ct);
        return item is null ? Result<AuditDetail>.Fail(Missing) :
            Result<AuditDetail>.Ok(new(item.Row, Summarize(item.Before), Summarize(item.After)));
    }

    private static IReadOnlyList<string> Summarize(string? raw)
    {
        if (raw is null) return [];
        try
        {
            using var json = JsonDocument.Parse(raw, new JsonDocumentOptions { MaxDepth = 16 });
            if (json.RootElement.ValueKind != JsonValueKind.Object) return [];
            var safe = new List<string>();
            if (json.RootElement.TryGetProperty("Status", out var status) && status.ValueKind == JsonValueKind.String &&
                Enum.TryParse<BookingStatus>(status.GetString(), out var value) && Enum.IsDefined(value) && value.ToString() == status.GetString())
                safe.Add($"Trạng thái: {value}");
            if (json.RootElement.TryGetProperty("IsActive", out var active) && active.ValueKind is JsonValueKind.True or JsonValueKind.False)
                safe.Add(active.GetBoolean() ? "Đang hoạt động" : "Đã ngừng hoạt động");
            return safe;
        }
        catch (JsonException) { return []; }
    }
}

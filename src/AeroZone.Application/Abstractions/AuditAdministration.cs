using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public sealed record AuditFilter(DateOnly? From, DateOnly? Through, string? Actor, string? ActorRole, int? BranchId,
    string? Action, AuditOutcome? Outcome, string? CorrelationId, string? EntityId, int Page = 1);

public sealed record AuditRow(long Id, DateTime CreatedAt, string Actor, string ActorRole, int? BranchId,
    string Action, string EntityType, string? EntityId, AuditOutcome Outcome, string CorrelationId);

public sealed record AuditDetail(AuditRow Row, IReadOnlyList<string> Before, IReadOnlyList<string> After);

public interface IAuditAdministration
{
    Task<Result<ManagementPage<AuditRow>>> ListAsync(AuditFilter filter, CancellationToken ct);
    Task<Result<AuditDetail>> FindAsync(long id, CancellationToken ct);
}

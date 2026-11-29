namespace AeroZone.Domain.Entities;

public sealed class AuditLog
{
    public long Id { get; set; }
    public int? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public int? ActorBranchId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public AuditOutcome Outcome { get; set; }
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public string? IpAddress { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string? ActorKey { get; set; }
    public string? Operation { get; set; }
    public string? RequestKey { get; set; }
    public string? RequestHash { get; set; }
    public string? ResultJson { get; set; }
}

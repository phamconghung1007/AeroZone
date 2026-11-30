namespace AeroZone.Domain.Entities;

public sealed class Customer
{
    public int Id { get; set; }
    public int? UserId { get; set; }
    public int MembershipTierId { get; set; }
    public int? OriginBranchId { get; set; }
    public int? CreatedByUserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string? Email { get; set; }
    public DateTime? PhoneVerifiedAt { get; set; }
    public DateTime? EmailVerifiedAt { get; set; }
    public int TotalPoints { get; set; }
    public bool IsActive { get; set; }
    public bool IsWalkIn { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

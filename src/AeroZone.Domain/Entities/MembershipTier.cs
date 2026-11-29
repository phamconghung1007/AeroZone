namespace AeroZone.Domain.Entities;

public sealed class MembershipTier
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int MinPoints { get; set; }
    public decimal DiscountPercent { get; set; }
    public string? Description { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

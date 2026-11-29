namespace AeroZone.Domain.Entities;

public sealed class PointTransaction
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int? BookingId { get; set; }
    public PointTransactionKind Kind { get; set; }
    public int Points { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public string AdjustmentKey { get; set; } = string.Empty;
}

namespace AeroZone.Domain.Entities;

public sealed class RefundRequest
{
    public int Id { get; set; }
    public int? BookingId { get; set; }
    public long? BankTransactionId { get; set; }
    public decimal Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public RefundStatus Status { get; set; }
    public DateTime RequestedAt { get; set; }
    public int? RequestedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public int? ApprovedByUserId { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public int? ResolvedByUserId { get; set; }
    public string? ResolutionNote { get; set; }
    public int? PaymentId { get; set; }
    public PaymentMethod? RefundMethod { get; set; }
    public string? ReferenceCode { get; set; }
    public DateTime? SettledAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

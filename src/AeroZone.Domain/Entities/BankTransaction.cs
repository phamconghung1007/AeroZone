namespace AeroZone.Domain.Entities;

public sealed class BankTransaction
{
    public long Id { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string ProviderTxnId { get; set; } = string.Empty;
    public string? ReferenceCode { get; set; }
    public string? BankBin { get; set; }
    public string AccountNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public bool IsIncoming { get; set; }
    public string? Content { get; set; }
    public string PayloadHash { get; set; } = string.Empty;
    public DateTime TransactionTime { get; set; }
    public DateTime ReceivedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public BankTxnStatus Status { get; set; }
    public int? BranchId { get; set; }
    public int? BookingId { get; set; }
    public int? ResolvedByUserId { get; set; }
    public string? ResolutionNote { get; set; }
    public decimal AppliedAmount { get; set; }
    public decimal RefundedAmount { get; set; }
    public int? ManualPaymentId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

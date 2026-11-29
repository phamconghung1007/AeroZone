namespace AeroZone.Domain.Entities;

public sealed class Payment
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public PaymentType PaymentType { get; set; }
    public DateTime PaymentTime { get; set; }
    public string? BankBinSnapshot { get; set; }
    public string? BankAccountNumberSnapshot { get; set; }
    public string? Notes { get; set; }
    public int? CreatedByUserId { get; set; }
    public string? ReferenceCode { get; set; }
    public long? BankTransactionId { get; set; }
}

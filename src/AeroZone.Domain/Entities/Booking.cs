namespace AeroZone.Domain.Entities;

public sealed class Booking
{
    public int Id { get; set; }
    public string BookingCode { get; set; } = string.Empty;
    public int CourtId { get; set; }
    public int CustomerId { get; set; }
    public int? FixedScheduleId { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public decimal OriginalAmount { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal FinalAmount { get; set; }
    public decimal DepositAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal DepositPercentSnapshot { get; set; }
    public int DepositDeadlineHoursSnapshot { get; set; }
    public int FreeCancelHoursSnapshot { get; set; }
    public int NoShowGraceMinutesSnapshot { get; set; }
    public int BankTransferGraceMinutesSnapshot { get; set; }
    public BookingStatus Status { get; set; }
    public BookingType BookingType { get; set; }
    public BookingChannel Channel { get; set; }
    public string? PayRef { get; set; }
    public string? BankBinSnapshot { get; set; }
    public string? BankAccountNumberSnapshot { get; set; }
    public string? BankAccountNameSnapshot { get; set; }
    public string? BankNameSnapshot { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? CreatedByUserId { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public string ContactName { get; set; } = string.Empty;
    public string? ContactPhone { get; set; }
    public string? Notes { get; set; }
    public int PriceRevision { get; set; }
    public DateTime? DepositDeadlineAt { get; set; }
    public DateTime? HoldExpiresAt { get; set; }
    public DateTime? CheckedInAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

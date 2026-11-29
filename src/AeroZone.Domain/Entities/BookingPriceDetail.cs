namespace AeroZone.Domain.Entities;

public sealed class BookingPriceDetail
{
    public int Id { get; set; }
    public int BookingId { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public decimal PricePerHour { get; set; }
    public decimal Amount { get; set; }
    public int Revision { get; set; }
    public bool IsCurrent { get; set; }
}

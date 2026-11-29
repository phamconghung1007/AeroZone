namespace AeroZone.Domain.Entities;

public sealed class BookingCodeSequence
{
    public DateOnly BookingDate { get; set; }
    public int LastSequence { get; set; }
}

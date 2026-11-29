namespace AeroZone.Domain.Entities;

public sealed class Court
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public string Name { get; set; } = string.Empty;
    public CourtType CourtType { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

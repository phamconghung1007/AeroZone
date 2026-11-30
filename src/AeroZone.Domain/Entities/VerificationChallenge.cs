namespace AeroZone.Domain.Entities;

public sealed class VerificationChallenge
{
    public int Id { get; set; }
    public int? UserId { get; set; }
    public string Destination { get; set; } = string.Empty;
    public VerificationChannel Channel { get; set; }
    public VerificationPurpose Purpose { get; set; }
    public string FlowHash { get; set; } = string.Empty;
    public string OperationHash { get; set; } = string.Empty;
    public string CodeHash { get; set; } = string.Empty;
    public string KeyVersion { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? NextResendAt { get; set; }
    public byte FailedAttempts { get; set; }
    public DateTime? ConsumedAt { get; set; }
    public DateTime? InvalidatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

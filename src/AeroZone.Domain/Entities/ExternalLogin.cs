namespace AeroZone.Domain.Entities;

public sealed class ExternalLogin
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public ExternalLoginProvider Provider { get; set; }
    public string ProviderSubject { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
}

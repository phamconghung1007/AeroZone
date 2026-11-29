namespace AeroZone.Domain.Entities;

public sealed class User
{
    public int Id { get; set; }
    public int? BranchId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public Role Role { get; set; }
    public bool IsActive { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTime? LockoutEnd { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public bool MustChangePassword { get; set; }
    public string SecurityStamp { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

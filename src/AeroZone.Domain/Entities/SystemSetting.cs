namespace AeroZone.Domain.Entities;

public sealed class SystemSetting
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public byte[] RowVersion { get; set; } = [];
}

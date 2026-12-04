using System.Globalization;
using AeroZone.Application.Common;

namespace AeroZone.Application.Abstractions;

public sealed record TierRow(int Id, string Name, int MinPoints, decimal DiscountPercent, string? Description, bool Referenced, byte[] Version);
public sealed record TierInput(string? Name, int MinPoints, decimal DiscountPercent, string? Description);
public interface ITierAdministration
{
    Task<Result<IReadOnlyList<TierRow>>> ListAsync(CancellationToken ct);
    Task<Result<int>> SaveAsync(int? id, TierInput input, byte[]? version, Guid correlation, CancellationToken ct);
    Task<Result<int>> DeleteAsync(int id, byte[] version, Guid correlation, CancellationToken ct);
}

public sealed record SettingRow(string Key, string Value, byte[] Version);
public interface ISettingsAdministration
{
    Task<Result<IReadOnlyList<SettingRow>>> ListAsync(CancellationToken ct);
    Task<Result<int>> SaveAsync(IReadOnlyList<SettingRow> input, Guid correlation, CancellationToken ct);
}
public interface ISettingsPreview
{
    Task<Result<SettingsSnapshot>> ReadAsync(CancellationToken ct);
}
public sealed record SettingsSnapshot(decimal DepositPercent, int MinDurationMinutes, int MaxDurationMinutes,
    int DepositDeadlineHours, int FreeCancelHours, int NoShowGraceMinutes, int MaxPendingPerCustomer,
    int LoginMaxAttempts, int LoginLockoutMinutes, int BankTransferGraceMinutes, int MinOnlineLeadMinutes);

public sealed record SettingRule(string Key, int Min, int Max, int Step = 1, bool Decimal = false, bool ReadOnly = false)
{
    internal bool Accepts(decimal value) => value >= Min && value <= Max &&
        (Decimal ? decimal.Round(value, 2) == value : value % Step == 0);

    public bool TryParse(string? input, out decimal value)
    {
        value = default;
        if (string.IsNullOrEmpty(input) || input.Length > 7 || input.Any(ch => !char.IsAsciiDigit(ch) && ch != '.'))
            return false;
        var dot = input.IndexOf('.');
        if (dot >= 0 && (!Decimal || dot == 0 || input.Length - dot is < 2 or > 3 || input.LastIndexOf('.') != dot))
            return false;
        return decimal.TryParse(input, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) &&
            Accepts(value);
    }
}

public static class SystemSettingRules
{
    internal static readonly SettingRule Deposit = new("DepositPercent", 0, 100, Decimal: true);
    internal static readonly SettingRule MinDuration = new("MinDurationMinutes", 60, 60, ReadOnly: true);
    internal static readonly SettingRule MaxDuration = new("MaxDurationMinutes", 60, 1080, 30);
    internal static readonly SettingRule OnlineLead = new("MinOnlineLeadMinutes", 30, 1440, 30);
    internal static readonly SettingRule NoShowGrace = new("NoShowGraceMinutes", 0, 120);

    public static IReadOnlyList<SettingRule> All { get; } = Array.AsReadOnly<SettingRule>(
    [
        Deposit,
        MinDuration,
        MaxDuration,
        new("DepositDeadlineHours", 1, 24),
        new("FreeCancelHours", 1, 168),
        NoShowGrace,
        new("MaxPendingPerCustomer", 1, 20),
        new("LoginMaxAttempts", 3, 10),
        new("LoginLockoutMinutes", 1, 120),
        new("BankTransferGraceMinutes", 0, 60),
        OnlineLead
    ]);

    public static SettingsSnapshot? Parse(IReadOnlyDictionary<string, string> values)
    {
        if (values.Count != All.Count)
            return null;
        var parsed = new decimal[All.Count];
        for (var i = 0; i < All.Count; i++)
            if (!values.TryGetValue(All[i].Key, out var raw) || !All[i].TryParse(raw, out parsed[i]))
                return null;
        return new(parsed[0], (int)parsed[1], (int)parsed[2], (int)parsed[3], (int)parsed[4], (int)parsed[5],
            (int)parsed[6], (int)parsed[7], (int)parsed[8], (int)parsed[9], (int)parsed[10]);
    }
}

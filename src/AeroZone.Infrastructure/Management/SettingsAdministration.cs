using System.Globalization;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Management.ManagementStore;

namespace AeroZone.Infrastructure.Management;

internal sealed class SettingsPreviewCache(TimeProvider clock) : IDisposable
{
    internal SemaphoreSlim Gate { get; } = new(1, 1);
    private SettingsSnapshot? value;
    private DateTimeOffset expires;

    internal SettingsSnapshot? Current => clock.GetUtcNow() < expires ? value : null;
    internal void Publish(SettingsSnapshot snapshot)
    {
        value = snapshot;
        expires = clock.GetUtcNow().AddSeconds(60);
    }

    internal void Clear() => value = null;
    public void Dispose() => Gate.Dispose();
}

internal sealed class SettingsAdministration(ManagementStore store, SettingsPreviewCache cache)
    : ISettingsAdministration, ISettingsPreview
{
    private static readonly Error InvalidSet = new("SETTINGS_INVALID", "Cần đủ 11 tham số trong miền hợp lệ. Thời lượng tối thiểu là 60 phút.");

    public async Task<Result<IReadOnlyList<SettingRow>>> ListAsync(CancellationToken ct)
    {
        await using var db = await store.OpenAsync(ct);
        if (await store.ReadActorAsync(db, true, ct) is null)
            return Result<IReadOnlyList<SettingRow>>.Fail(Forbidden);
        var rows = await db.SystemSettings.AsNoTracking().Select(x => new SettingRow(x.Key, x.Value, x.RowVersion)).ToArrayAsync(ct);
        return rows.Length == SystemSettingRules.All.Count && SystemSettingRules.All.All(rule => rows.Any(row => row.Key == rule.Key))
            ? Result<IReadOnlyList<SettingRow>>.Ok(rows)
            : Result<IReadOnlyList<SettingRow>>.Fail(InvalidSet);
    }

    public async Task<Result<SettingsSnapshot>> ReadAsync(CancellationToken ct)
    {
        await cache.Gate.WaitAsync(ct);
        try
        {
            if (cache.Current is { } hit)
                return Result<SettingsSnapshot>.Ok(hit);
            await using var db = await store.OpenAsync(ct);
            var values = await db.SystemSettings.AsNoTracking().ToDictionaryAsync(x => x.Key, x => x.Value, ct);
            if (SystemSettingRules.Parse(values) is not { } snapshot)
                return Result<SettingsSnapshot>.Fail(InvalidSet);
            cache.Publish(snapshot);
            return Result<SettingsSnapshot>.Ok(snapshot);
        }
        finally { cache.Gate.Release(); }
    }

    public async Task<Result<int>> SaveAsync(IReadOnlyList<SettingRow> input, Guid correlation, CancellationToken ct)
    {
        await cache.Gate.WaitAsync(ct);
        try
        {
            var result = await store.ChangeAsync("SystemSettings.Updated", null, correlation, true, [SystemConfigurationLocks.Settings], null,
                async (db, actor, unusedTarget) =>
                {
                    if (input.Count != SystemSettingRules.All.Count || input.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != input.Count)
                        return Result<int>.Fail(InvalidSet);
                    var sent = input.ToDictionary(x => x.Key, StringComparer.Ordinal);
                    var existing = await db.SystemSettings.ToDictionaryAsync(x => x.Key, StringComparer.Ordinal, ct);
                    if (existing.Count != input.Count || SystemSettingRules.Parse(
                            sent.ToDictionary(x => x.Key, x => x.Value.Value, StringComparer.Ordinal)) is null)
                        return Result<int>.Fail(InvalidSet);
                    var before = new Dictionary<string, string>();
                    var after = new Dictionary<string, string>();
                    foreach (var rule in SystemSettingRules.All)
                    {
                        if (!existing.TryGetValue(rule.Key, out var row))
                            return Result<int>.Fail(InvalidSet);
                        var value = sent[rule.Key];
                        if (!SameVersion(row.RowVersion, value.Version))
                            return Result<int>.Fail(Conflict);
                        if (rule.ReadOnly && row.Value != value.Value)
                            return Result<int>.Fail(InvalidSet);
                        rule.TryParse(value.Value, out var number);
                        var canonical = number.ToString("0.##", CultureInfo.InvariantCulture);
                        if (row.Value == canonical)
                            continue;
                        before.Add(row.Key, rule.TryParse(row.Value, out _) ? row.Value : "[invalid]");
                        row.Value = canonical;
                        after.Add(row.Key, canonical);
                    }
                    if (after.Count != 0)
                        store.Record(db, actor, "SystemSettings.Updated", null, correlation, before, after);
                    return Result<int>.Ok(after.Count);
                }, ct);
            if (result.IsSuccess)
                cache.Clear();
            return result;
        }
        finally { cache.Gate.Release(); }
    }
}

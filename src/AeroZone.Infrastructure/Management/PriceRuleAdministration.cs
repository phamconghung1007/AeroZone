using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Management.ManagementStore;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Management;

internal sealed class PriceRuleAdministration(ManagementStore store) : IPriceRuleAdministration, ICurrentPrices
{
    private const string Replaced = "PriceRule.Replaced";
    private static readonly Error Unavailable = new("PRC_NOT_COVERED", "Bảng giá hiện chưa sẵn sàng.");
    private static readonly Error OtherDayInvalid = new("PRC_NOT_COVERED", "Bộ giá của loại ngày còn lại chưa hợp lệ. Hãy sửa bộ đó trước.");
    private static readonly Error Stale = new("MANAGE_STALE", "Bộ giá đã thay đổi. Hãy mở bảng giá hiện tại trước khi lưu lại bản nháp.");

    public Task<Result<PriceSet>> LoadAsync(DayType day, CancellationToken ct) =>
        ReadConsistentAsync(async (db, rows) =>
        {
            if (await store.ReadActorAsync(db, true, ct) is null)
                return Result<PriceSet>.Fail(Forbidden);
            if (!Enum.IsDefined(day))
                return Result<PriceSet>.Fail(Invalid);
            var selected = rows.Where(row => row.DayType == day).ToArray();
            return Result<PriceSet>.Ok(new(day, Version(day, selected), selected.Select(Band).ToArray()));
        }, ct);

    public Task<Result<IReadOnlyList<PriceBand>>> ReadAsync(CancellationToken ct) =>
        ReadConsistentAsync((_, rows) => Task.FromResult(HasCoverage(rows)
            ? Result<IReadOnlyList<PriceBand>>.Ok(rows.Select(Band).ToArray())
            : Result<IReadOnlyList<PriceBand>>.Fail(Unavailable)), ct);

    public async Task<Result<int>> ReplaceAsync(DayType day, string? expectedVersion, IReadOnlyList<PriceDraftRow> draft,
        Guid correlation, CancellationToken ct)
    {
        var submitted = draft.ToArray();
        var coverage = PriceCoverageValidator.CheckCoverage(day.ToString(), submitted);
        if (!coverage.Valid || expectedVersion is not { Length: 64 } || !expectedVersion.All(char.IsAsciiHexDigit))
        {
            var issue = coverage.Issues.FirstOrDefault();
            return await store.RejectInvalidAsync<int>(Replaced, null, correlation, ct,
                issue is null ? Invalid : new Error(issue.Code, issue.Message));
        }

        return await store.ChangeAsync(Replaced, null, correlation, true, [SystemConfigurationLocks.Prices], null,
            async (db, actor, _) =>
            {
                var current = await Active(db.PriceRules).ToArrayAsync(ct);
                var selected = current.Where(row => row.DayType == day).ToArray();
                if (!string.Equals(expectedVersion, Version(day, selected), StringComparison.Ordinal))
                    return Result<int>.Fail(Stale);
                var otherDay = day == DayType.Weekday ? DayType.Weekend : DayType.Weekday;
                if (!Check(otherDay, current.Where(row => row.DayType == otherDay)))
                    return Result<int>.Fail(OtherDayInvalid);
                var validated = PriceCoverageValidator.CheckCoverage(day.ToString(), submitted);
                if (!validated.Valid)
                    return Result<int>.Fail(Invalid);

                foreach (var old in selected)
                    old.IsActive = false;
                await db.SaveChangesAsync(ct);

                var replacement = validated.Bands.Select(band => new PriceRule
                {
                    DayType = band.DayType, StartMinute = band.StartMinute, EndMinute = band.EndMinute,
                    PricePerHour = band.PricePerHour, IsActive = true
                }).ToArray();
                db.PriceRules.AddRange(replacement);
                await db.SaveChangesAsync(ct);
                var effective = await Active(db.PriceRules.AsNoTracking()).ToArrayAsync(ct);
                if (!HasCoverage(effective))
                    return Result<int>.Fail(Unavailable);
                store.Record(db, actor, Replaced, null, correlation, AuditSet(day, selected),
                    AuditSet(day, effective.Where(row => row.DayType == day)));
                return Result<int>.Ok(replacement.Length);
            }, ct, isolation: IsolationLevel.Serializable, handleWriteFailure: true);
    }

    internal static bool HasCoverage(IEnumerable<PriceRule> rules)
    {
        var active = rules.Where(row => row.IsActive).ToArray();
        return active.All(row => Enum.IsDefined(row.DayType)) &&
            Enum.GetValues<DayType>().All(day => Check(day, active.Where(row => row.DayType == day)));
    }

    private static bool Check(DayType day, IEnumerable<PriceRule> rows) =>
        PriceCoverageValidator.CheckCoverage(day.ToString(), rows.Select(row => PriceCoverageValidator.Draft(Band(row))).ToArray()).Valid;

    private async Task<Result<T>> ReadConsistentAsync<T>(Func<AppDbContext, PriceRule[], Task<Result<T>>> read, CancellationToken ct)
    {
        try
        {
            return await RetryAsync(async () =>
            {
                await using var db = await store.OpenAsync(ct);
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                await LockAsync(db, [SystemConfigurationLocks.Prices], ct, shared: true);
                var rows = await Active(db.PriceRules.AsNoTracking()).ToArrayAsync(ct);
                var result = await read(db, rows);
                await transaction.CommitAsync(ct);
                return result;
            }, ct);
        }
        catch (SqlException)
        {
            return Result<T>.Fail(Unavailable);
        }
    }

    private static IOrderedQueryable<PriceRule> Active(IQueryable<PriceRule> source) =>
        source.Where(row => row.IsActive).OrderBy(row => row.DayType).ThenBy(row => row.StartMinute).ThenBy(row => row.Id);

    private static PriceBand Band(PriceRule row) => new(row.DayType, row.StartMinute, row.EndMinute, row.PricePerHour);

    private static object AuditSet(DayType day, IEnumerable<PriceRule> rows) => new
    {
        DayType = day.ToString(),
        Rules = rows.Select(row => new { row.Id, row.StartMinute, row.EndMinute, row.PricePerHour }).ToArray()
    };

    private static string Version(DayType day, IEnumerable<PriceRule> rows) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(AuditSet(day, rows))));
}

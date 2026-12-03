using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public sealed record PriceBand(DayType DayType, int StartMinute, int EndMinute, decimal PricePerHour);
public sealed record PriceDraftRow(string DayType, string StartMinute, string EndMinute, string PricePerHour);
public sealed record PriceSet(DayType DayType, string Version, IReadOnlyList<PriceBand> Bands);
public sealed record PriceDiagnostic(string Code, string Message, int? Row = null, string? Field = null,
    int? StartMinute = null, int? EndMinute = null);
public sealed record PriceCoverage(IReadOnlyList<PriceBand> Bands, IReadOnlyList<PriceDiagnostic> Issues)
{
    public bool Valid => Issues.Count == 0;
}

public interface IPriceRuleAdministration
{
    Task<Result<PriceSet>> LoadAsync(DayType day, CancellationToken ct);
    Task<Result<int>> ReplaceAsync(DayType day, string? expectedVersion, IReadOnlyList<PriceDraftRow> draft,
        Guid correlation, CancellationToken ct);
}

public interface ICurrentPrices
{
    Task<Result<IReadOnlyList<PriceBand>>> ReadAsync(CancellationToken ct);
}

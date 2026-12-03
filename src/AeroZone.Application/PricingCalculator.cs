using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using static AeroZone.Application.PriceCoverageValidator;

namespace AeroZone.Application;

public sealed record BookingPricingPolicy(BookingType Type, bool IsWalkInCustomer, decimal DiscountPercent, decimal DepositPercent);

public sealed class BookingPriceBlock
{
    internal BookingPriceBlock(DateTime start, DateTime end, decimal pricePerHour)
    {
        Start = start;
        End = end;
        PricePerHour = pricePerHour;
    }

    public DateTime Start { get; }
    public DateTime End { get; }
    public decimal PricePerHour { get; }
    public decimal Amount => PricePerHour / 2m;
}

public sealed class BookingPriceQuote
{
    internal BookingPriceQuote(BookingInterval interval, DayType dayType, IEnumerable<BookingPriceBlock> blocks,
        decimal originalAmount, decimal discountPercent, decimal finalAmount, decimal depositPercentSnapshot, decimal depositAmount)
    {
        Interval = interval;
        DayType = dayType;
        Blocks = Array.AsReadOnly(blocks.ToArray());
        OriginalAmount = originalAmount;
        DiscountPercent = discountPercent;
        FinalAmount = finalAmount;
        DepositPercentSnapshot = depositPercentSnapshot;
        DepositAmount = depositAmount;
    }

    public BookingInterval Interval { get; }
    public DayType DayType { get; }
    public IReadOnlyList<BookingPriceBlock> Blocks { get; }
    public decimal OriginalAmount { get; }
    public decimal DiscountPercent { get; }
    public decimal FinalAmount { get; }
    public decimal DepositPercentSnapshot { get; }
    public decimal DepositAmount { get; }
}

public static class PricingCalculator
{
    /// <summary>Uses the active global price bands supplied by the caller for the relevant operating day.</summary>
    public static Result<BookingPriceQuote> Calculate(BookingInterval interval, IReadOnlyList<PriceBand> activePrices,
        BookingPricingPolicy policy)
    {
        if (interval is null || activePrices is null || policy is null)
            return Fail("VAL_FORMAT", "Thiếu dữ liệu tính giá đặt sân.");
        if (policy.Type is not (BookingType.Single or BookingType.Fixed or BookingType.WalkIn) ||
            (policy.Type == BookingType.WalkIn) != interval.IsWalkIn)
            return Fail("VAL_FORMAT", "Loại đặt sân không hợp lệ.", nameof(policy.Type));
        if (policy.DiscountPercent is < 0 or > 100 || decimal.Round(policy.DiscountPercent, 2) != policy.DiscountPercent)
            return Fail("VAL_FORMAT", "Tỷ lệ chiết khấu phải từ 0 đến 100 và có tối đa hai chữ số thập phân.",
                nameof(policy.DiscountPercent));
        if (!SystemSettingRules.Deposit.Accepts(policy.DepositPercent))
            return Fail("VAL_FORMAT", "Tỷ lệ đặt cọc không hợp lệ.", nameof(policy.DepositPercent));
        if (activePrices.Any(band => band is null || band.DayType is not (DayType.Weekday or DayType.Weekend)))
            return Fail("VAL_FORMAT", "Dữ liệu bảng giá không hợp lệ.");

        var day = interval.Start.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
            ? DayType.Weekend : DayType.Weekday;
        var coverage = CheckCoverage(day.ToString(), activePrices.Where(band => band.DayType == day).Select(Draft).ToArray());
        if (!coverage.Valid)
        {
            // Empty input includes a missing-coverage diagnostic alongside the editor's required-field error.
            var issue = coverage.Issues.First(diagnostic => diagnostic.Code != "VAL_REQUIRED");
            return Fail(issue.Code, issue.Message, issue.Field);
        }

        var blocks = new List<BookingPriceBlock>(interval.DurationMinutes / Step);
        var midnight = interval.Start.Date;
        var bandIndex = 0;
        var total = 0m;
        for (var start = interval.Start; start < interval.End; start = start.AddMinutes(Step))
        {
            var minute = (int)((start - midnight).Ticks / TimeSpan.TicksPerMinute);
            while (minute >= coverage.Bands[bandIndex].EndMinute)
                bandIndex++;
            var rate = coverage.Bands[bandIndex].PricePerHour;
            var block = new BookingPriceBlock(start, start.AddMinutes(Step), rate);
            blocks.Add(block);
            total += block.Amount;
        }

        var discount = policy.IsWalkInCustomer ? 0m : policy.DiscountPercent;
        var original = Math.Round(total, 0, MidpointRounding.AwayFromZero);
        var final = Math.Round(original * (1m - discount / 100m), 0, MidpointRounding.AwayFromZero);
        var deposit = interval.IsWalkIn
            ? 0m : Math.Min(final, Math.Ceiling(final * policy.DepositPercent / 100m / 1000m) * 1000m);
        return Result<BookingPriceQuote>.Ok(new BookingPriceQuote(interval, day, blocks,
            original, discount, final, policy.DepositPercent, deposit));
    }

    private static Result<BookingPriceQuote> Fail(string code, string message, string? field = null) =>
        Result<BookingPriceQuote>.Fail(new Error(code, message, field));
}

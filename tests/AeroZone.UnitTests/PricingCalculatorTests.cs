using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using Xunit;
using static AeroZone.UnitTests.BookingTimeRulesTests;

namespace AeroZone.UnitTests;

public sealed class PricingCalculatorTests
{
    private static readonly BookingPricingPolicy Policy = new(BookingType.Single, false, 10m, 30m);
    private static readonly PriceBand[] StandardPrices =
    [
        new(DayType.Weekday, 360, 1020, 80_000m),
        new(DayType.Weekday, 1020, 1260, 120_000m),
        new(DayType.Weekday, 1260, 1440, 80_000m),
        new(DayType.Weekend, 360, 1020, 100_000m),
        new(DayType.Weekend, 1020, 1260, 150_000m),
        new(DayType.Weekend, 1260, 1440, 100_000m)
    ];

    private static BookingInterval Interval(int start, int end) =>
        Assert.IsType<BookingInterval>(BookingTimeRules.Validate(At(start), At(end), BookingChannel.Counter,
            LocalNow(360), Settings with { MaxDurationMinutes = 1080 }).Data);

    [Fact]
    public void SrsPriceExamplePreservesFourExactContiguousBlocks()
    {
        var interval = Interval(990, 1110);
        var quote = Assert.IsType<BookingPriceQuote>(PricingCalculator.Calculate(interval, StandardPrices, Policy).Data);
        Assert.Equal(DayType.Weekday, quote.DayType);
        Assert.Same(interval, quote.Interval);
        Assert.Equal(120, quote.Interval.DurationMinutes);
        Assert.Equal(220_000m, quote.OriginalAmount);
        Assert.Equal(10m, quote.DiscountPercent);
        Assert.Equal(198_000m, quote.FinalAmount);
        Assert.Equal(30m, quote.DepositPercentSnapshot);
        Assert.Equal(60_000m, quote.DepositAmount);
        Assert.Equal(new (DateTime, DateTime, decimal, decimal)[]
        {
            (At(990), At(1020), 80_000m, 40_000m),
            (At(1020), At(1050), 120_000m, 60_000m),
            (At(1050), At(1080), 120_000m, 60_000m),
            (At(1080), At(1110), 120_000m, 60_000m)
        }, quote.Blocks.Select(block => (block.Start, block.End, block.PricePerHour, block.Amount)));
        var blocks = Assert.IsAssignableFrom<IList<BookingPriceBlock>>(quote.Blocks);
        Assert.Throws<NotSupportedException>(() => blocks[0] = blocks[1]);
    }

    [Fact]
    public void R2FractionalBlockAndRoundOrder()
    {
        var interval = Interval(990, 1050);
        var bands = StandardPrices.ToArray();
        bands[0] = bands[0] with { PricePerHour = 80_001m };
        var example = Assert.IsType<BookingPriceQuote>(PricingCalculator.Calculate(interval, bands, Policy).Data);
        Assert.Equal(new[] { 40_000.5m, 60_000m }, example.Blocks.Select(block => block.Amount));
        Assert.Equal((100_001m, 90_001m, 28_000m), (example.OriginalAmount, example.FinalAmount, example.DepositAmount));

        bands[0] = bands[0] with { PricePerHour = 1m };
        bands[1] = bands[1] with { PricePerHour = 4m };
        var midpoint = Assert.IsType<BookingPriceQuote>(PricingCalculator.Calculate(interval, bands, Policy with { DiscountPercent = 50m }).Data);
        Assert.Equal(new[] { 0.5m, 2m }, midpoint.Blocks.Select(block => block.Amount));
        Assert.Equal((3m, 2m), (midpoint.OriginalAmount, midpoint.FinalAmount));

        bands[1] = bands[1] with { PricePerHour = 3m };
        var sum = Assert.IsType<BookingPriceQuote>(PricingCalculator.Calculate(interval, bands, Policy).Data);
        Assert.Equal(new[] { 0.5m, 1.5m }, sum.Blocks.Select(block => block.Amount));
        Assert.Equal(2m, sum.OriginalAmount);
    }

    [Theory]
    [InlineData(2, 1380, 1440, DayType.Weekday, 80_000, 72_000, 22_000)]
    [InlineData(3, 990, 1110, DayType.Weekend, 275_000, 247_500, 75_000)]
    [InlineData(4, 990, 1110, DayType.Weekend, 275_000, 247_500, 75_000)]
    [InlineData(4, 1380, 1440, DayType.Weekend, 100_000, 90_000, 27_000)]
    public void DayTypeFollowsLocalStartThroughMidnight(int offset, int start, int end, DayType day,
        int original, int final, int deposit)
    {
        var interval = Interval(offset * 1440 + start, offset * 1440 + end);
        var quote = Assert.IsType<BookingPriceQuote>(PricingCalculator.Calculate(interval, StandardPrices.Reverse().ToArray(), Policy).Data);
        Assert.Equal(day, quote.DayType);
        Assert.Equal(((decimal)original, (decimal)final, (decimal)deposit), (quote.OriginalAmount, quote.FinalAmount, quote.DepositAmount));
        Assert.Equal(interval.End, quote.Blocks[^1].End);
    }

    [Fact]
    public void LocalSaturdayCanStartWhileNowIsFridayUtc()
    {
        var now = new DateTimeOffset(2026, 12, 4, 23, 0, 0, TimeSpan.Zero);
        var interval = Assert.IsType<BookingInterval>(BookingTimeRules.Validate(At(4680), At(4740),
            BookingChannel.Counter, now, Settings).Data);
        Assert.Equal(DayType.Weekend, PricingCalculator.Calculate(interval, StandardPrices, Policy).Data?.DayType);
    }

    [Fact]
    public void CrossingBothPriceBoundariesUsesAllThreeBands()
    {
        var quote = Assert.IsType<BookingPriceQuote>(PricingCalculator.Calculate(Interval(990, 1290), StandardPrices, Policy).Data);
        Assert.Equal(560_000m, quote.OriginalAmount);
        Assert.Equal(new[] { 40_000m, 60_000m, 60_000m, 60_000m, 60_000m, 60_000m, 60_000m, 60_000m, 60_000m, 40_000m },
            quote.Blocks.Select(block => block.Amount));
    }

    [Fact]
    public void FailsClosedForEmptyIncompleteOverlappingOrMalformedPriceSets()
    {
        var interval = Interval(600, 660);
        Assert.Equal("PRC_NOT_COVERED", PricingCalculator.Calculate(interval, [], Policy).Error?.Code);
        Assert.Equal("PRC_NOT_COVERED", PricingCalculator.Calculate(interval, StandardPrices.Where(b => b.DayType == DayType.Weekend).ToArray(), Policy).Error?.Code);
        Assert.Equal("PRC_NOT_COVERED", PricingCalculator.Calculate(interval, [new(DayType.Weekday, 630, 1440, 10m)], Policy).Error?.Code);
        Assert.Equal("PRC_NOT_COVERED", PricingCalculator.Calculate(interval, [new(DayType.Weekday, 360, 1410, 10m)], Policy).Error?.Code);
        Assert.Equal("PRC_OVERLAP", PricingCalculator.Calculate(interval,
            [new(DayType.Weekday, 360, 1440, 10m), new(DayType.Weekday, 600, 630, 20m)], Policy).Error?.Code);
        foreach (var malformed in new PriceBand[]
        {
            new(DayType.Weekday, 360, 1440, -1m), new(DayType.Weekday, 360, 1440, 100_000_001m),
            new(DayType.Weekday, 360, 1440, 1.5m), new(DayType.Weekday, 365, 1440, 10m),
            new((DayType)999, 360, 1440, 10m)
        })
            Assert.Equal("VAL_FORMAT", PricingCalculator.Calculate(interval, [malformed], Policy).Error?.Code);
    }

    [Theory]
    [InlineData(0, 0, 30, BookingType.Single, false, 0, 0)]
    [InlineData(10000, 100, 30, BookingType.Single, false, 0, 0)]
    [InlineData(10000, 5, 0, BookingType.Single, false, 9500, 0)]
    [InlineData(10000, 0, 100, BookingType.Fixed, false, 10000, 10000)]
    [InlineData(999, 0, 30, BookingType.Single, false, 999, 999)]
    [InlineData(10000, 10, 30, BookingType.WalkIn, false, 9000, 0)]
    [InlineData(10000, 10, 30, BookingType.WalkIn, true, 10000, 0)]
    public void WholeVndDiscountDepositCapAndWalkIn(int rate, int discount, int depositPercent, BookingType type,
        bool anonymous, int final, int deposit)
    {
        var interval = type == BookingType.WalkIn
            ? Assert.IsType<BookingInterval>(BookingTimeRules.NormalizeWalkIn(At(660), LocalNow(618), Settings).Data)
            : Interval(600, 660);
        var quote = Assert.IsType<BookingPriceQuote>(PricingCalculator.Calculate(interval,
            [new(DayType.Weekday, 360, 1440, rate)], new(type, anonymous, discount, depositPercent)).Data);
        Assert.Equal((decimal)rate, quote.OriginalAmount);
        Assert.Equal((decimal)final, quote.FinalAmount);
        Assert.Equal((decimal)deposit, quote.DepositAmount);
        Assert.Equal((decimal)depositPercent, quote.DepositPercentSnapshot);
        Assert.Equal(anonymous ? 0m : discount, quote.DiscountPercent);
    }

    [Fact]
    public void InvalidInputsAndWalkInModeMismatchCannotProduceAQuote()
    {
        var interval = Interval(600, 660);
        var walkIn = Assert.IsType<BookingInterval>(BookingTimeRules.NormalizeWalkIn(At(660), LocalNow(618), Settings).Data);
        Assert.Equal("VAL_FORMAT", PricingCalculator.Calculate(null!, StandardPrices, Policy).Error?.Code);
        Assert.Equal("VAL_FORMAT", PricingCalculator.Calculate(interval, null!, Policy).Error?.Code);
        Assert.Equal("VAL_FORMAT", PricingCalculator.Calculate(interval, [null!], Policy).Error?.Code);
        Assert.Equal("VAL_FORMAT", PricingCalculator.Calculate(interval, StandardPrices, null!).Error?.Code);
        Assert.Equal("VAL_FORMAT", PricingCalculator.Calculate(interval, StandardPrices, Policy with { Type = (BookingType)99 }).Error?.Code);
        Assert.Equal("VAL_FORMAT", PricingCalculator.Calculate(interval, StandardPrices, Policy with { Type = BookingType.WalkIn }).Error?.Code);
        Assert.Equal("VAL_FORMAT", PricingCalculator.Calculate(walkIn, StandardPrices, Policy).Error?.Code);
    }

    [Fact]
    public void MixedCoverageErrorsUseEarliestInvalidSlotAndInputCannotMutateQuote()
    {
        var interval = Interval(600, 660);
        PriceBand[] gapFirst = [new(DayType.Weekday, 360, 390, 1m), new(DayType.Weekday, 420, 1440, 2m), new(DayType.Weekday, 480, 510, 3m)];
        PriceBand[] overlapFirst = [new(DayType.Weekday, 360, 450, 1m), new(DayType.Weekday, 390, 420, 2m), new(DayType.Weekday, 480, 1440, 3m)];
        Assert.Equal("PRC_NOT_COVERED", PricingCalculator.Calculate(interval, gapFirst.Reverse().ToArray(), Policy).Error?.Code);
        Assert.Equal("PRC_OVERLAP", PricingCalculator.Calculate(interval, overlapFirst.Reverse().ToArray(), Policy).Error?.Code);

        PriceBand[] input = [new(DayType.Weekday, 360, 1440, 10.000m)];
        var quote = Assert.IsType<BookingPriceQuote>(PricingCalculator.Calculate(interval, input,
            Policy with { DiscountPercent = 5.000m, DepositPercent = 12.3400m }).Data);
        input[0] = input[0] with { PricePerHour = 100m };
        Assert.Equal(new[] { 5m, 5m }, quote.Blocks.Select(block => block.Amount));
        Assert.Equal((10m, 10m, 10m), (quote.OriginalAmount, quote.FinalAmount, quote.DepositAmount));
        Assert.Equal(12.34m, quote.DepositPercentSnapshot);
    }

    [Fact]
    public void PercentPrecisionAndMaximumPriceDuration()
    {
        var interval = Interval(360, 1440);
        PriceBand[] bands = [new(DayType.Weekday, 360, 1440, 100_000_000m)];
        var quote = Assert.IsType<BookingPriceQuote>(PricingCalculator.Calculate(interval, bands,
            Policy with { DiscountPercent = 0m, DepositPercent = 12.34m }).Data);
        Assert.Equal(36, quote.Blocks.Count);
        Assert.Equal(1_800_000_000m, quote.OriginalAmount);
        Assert.Equal(1_800_000_000m, quote.FinalAmount);
        Assert.Equal(222_120_000m, quote.DepositAmount);
        foreach (var invalid in new[] { -0.01m, 100.01m, 0.001m })
        {
            Assert.Equal("DiscountPercent", PricingCalculator.Calculate(interval, bands, Policy with { DiscountPercent = invalid }).Error?.Field);
            Assert.Equal("DepositPercent", PricingCalculator.Calculate(interval, bands, Policy with { DepositPercent = invalid }).Error?.Field);
        }
    }
}

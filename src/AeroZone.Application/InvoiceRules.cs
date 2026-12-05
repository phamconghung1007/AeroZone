using AeroZone.Application.Abstractions;
using AeroZone.Domain;

namespace AeroZone.Application;

public static class InvoiceRules
{
    public static bool ValidPriceSnapshot(DateTime start, DateTime end, IReadOnlyList<BookingBlockSnapshot> blocks,
        decimal original, decimal percent, decimal final)
    {
        if (blocks.Count == 0 || percent is < 0 or > 100 || !BookingLifecycleRules.IsMoney(original) ||
            !BookingLifecycleRules.IsMoney(final))
            return false;
        var next = start;
        decimal total = 0;
        foreach (var block in blocks)
        {
            if (block.Start != next || block.End - block.Start != TimeSpan.FromMinutes(30) || block.End > end ||
                !BookingLifecycleRules.IsMoney(block.PricePerHour) || block.PricePerHour > 100_000_000 ||
                block.Amount != block.PricePerHour / 2)
                return false;
            total += block.Amount;
            next = block.End;
        }
        return next == end && Round(total) == original && Round(original * (100 - percent) / 100) == final;
    }

    public static decimal Remaining(BookingStatus status, BookingDepositBalance balance) =>
        status is BookingStatus.Pending or BookingStatus.Confirmed or BookingStatus.CheckedIn
            ? balance.RemainingSettlement : 0;

    private static decimal Round(decimal amount) => decimal.Round(amount, 0, MidpointRounding.AwayFromZero);
}

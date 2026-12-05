using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application;

public static class BookingLoyaltyRules
{
    public static readonly Error InvalidLedger = new("LOY_LEDGER_INCONSISTENT",
        "Chưa thể xác nhận sổ điểm. Vui lòng kiểm tra trước khi ghi nhận.");

    public static Result<int> Target(BookingStatus status, bool anonymous, decimal paid, decimal final)
    {
        if (!Enum.IsDefined(status) || !BookingLifecycleRules.IsMoney(paid) || !BookingLifecycleRules.IsMoney(final))
            return Result<int>.Fail(InvalidLedger);
        if (status != BookingStatus.Completed || anonymous)
            return Result<int>.Ok(0);
        var points = decimal.Floor(Math.Min(paid, final) / 10_000m);
        return points <= int.MaxValue ? Result<int>.Ok((int)points) : Result<int>.Fail(InvalidLedger);
    }

    public static Result<int> ApplyDelta(int storedTotal, long ledgerTotal, long nonBooking, long bookingPoints,
        int target, bool anonymous)
    {
        if (ledgerTotal != storedTotal || storedTotal < 0 || nonBooking < 0 || bookingPoints < 0 ||
            nonBooking > ledgerTotal || bookingPoints > ledgerTotal - nonBooking || target < 0 ||
            anonymous && (storedTotal != 0 || target != 0))
            return Result<int>.Fail(InvalidLedger);
        var delta = target - bookingPoints;
        var newTotal = ledgerTotal + delta;
        return newTotal is >= 0 and <= int.MaxValue ? Result<int>.Ok((int)delta) : Result<int>.Fail(InvalidLedger);
    }

    public static Result<int> SelectTier(int total, int current, IReadOnlyList<(int Id, int Minimum)> thresholds)
    {
        if (total < 0 || thresholds.Count(x => x.Minimum == 0) != 1 ||
            thresholds.Any(x => x.Id <= 0 || x.Minimum < 0) ||
            thresholds.Select(x => x.Id).Distinct().Count() != thresholds.Count ||
            thresholds.Select(x => x.Minimum).Distinct().Count() != thresholds.Count ||
            !thresholds.Any(x => x.Id == current))
            return Result<int>.Fail(InvalidLedger);
        return Result<int>.Ok(thresholds.Where(x => x.Id == current || x.Minimum <= total).MaxBy(x => x.Minimum).Id);
    }
}

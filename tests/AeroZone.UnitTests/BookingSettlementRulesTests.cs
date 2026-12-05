using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using Xunit;

namespace AeroZone.UnitTests;

public sealed class BookingSettlementRulesTests
{
    [Theory]
    [InlineData(198000, 60000, 0, 138000, BookingStatus.Completed)]
    [InlineData(198000, 60000, 0, 50000, BookingStatus.CheckedIn)]
    [InlineData(198000, 198000, 0, 0, BookingStatus.Completed)]
    [InlineData(0, 0, 0, 0, BookingStatus.Completed)]
    [InlineData(198000, 210000, 10000, 0, BookingStatus.Completed)]
    [InlineData(198000, 180000, 10000, 18000, BookingStatus.CheckedIn)]
    public void CompletionUsesNetAndCapsNewPaymentByGross(int final, int paid, int reserved, int collected, BookingStatus expected)
    {
        var plan = BookingLifecycleRules.PlanSettlement(BookingType.Single, BookingStatus.CheckedIn, new(final, 0, paid, reserved),
            paid, collected, SettlementOperation.CompleteBooking);
        Assert.True(plan.IsSuccess);
        Assert.Equal(expected, plan.Data!.Status);
        Assert.Equal(paid + collected - reserved, plan.Data.Balance.NetPaid);
    }

    [Fact]
    public void CompletionRejectsInvalidStateMoneyLedgerAndExhaustedGrossCap()
    {
        var balance = new BookingDepositBalance(198_000, 60_000, 198_000, 1);
        string? Check(decimal amount, decimal paid = 198_000, BookingStatus status = BookingStatus.CheckedIn) =>
            BookingLifecycleRules.PlanSettlement(BookingType.Single, status, balance, paid, amount, SettlementOperation.CompleteBooking).Error?.Code;
        Assert.Equal("PAY_INVALID_STATE", Check(0));
        Assert.Equal("PAY_EXCEEDS", Check(1));
        Assert.Equal("PAY_LEDGER_INCONSISTENT", Check(0, paid: 197_999));
        foreach (var state in new[] { BookingStatus.Pending, BookingStatus.Confirmed, BookingStatus.Completed, BookingStatus.NoShow, BookingStatus.Cancelled })
            Assert.Equal("BKG_INVALID_STATE", Check(0, status: state));
        foreach (var amount in new[] { -1m, 0.01m, 1_000_000_000_000_000_000m })
            Assert.Equal("VAL_FORMAT", Check(amount));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(9999, 0)]
    [InlineData(10000, 1)]
    [InlineData(19999, 1)]
    [InlineData(20000, 2)]
    public void TargetFloorsDiscountedConfirmedMoney(int amount, int points)
    {
        Assert.Equal(points, BookingLoyaltyRules.Target(BookingStatus.Completed, false, amount + 30_000, amount).Data);
        Assert.Equal(points, BookingLoyaltyRules.Target(BookingStatus.Completed, false, amount, amount + 30_000).Data);
        Assert.Equal(0, BookingLoyaltyRules.Target(BookingStatus.Completed, true, amount, amount).Data);
        Assert.Equal(0, BookingLoyaltyRules.Target(BookingStatus.CheckedIn, false, amount, amount).Data);
        Assert.False(BookingLoyaltyRules.Target(BookingStatus.Completed, false, -1, amount).IsSuccess);
        Assert.False(BookingLoyaltyRules.Target(BookingStatus.Completed, false, 999_999_999_999_999_999m, 999_999_999_999_999_999m).IsSuccess);
    }

    [Fact]
    public void DeltaUsesEntireLedgerAndPreservesNonbookingBalance()
    {
        Assert.Equal(1, BookingLoyaltyRules.ApplyDelta(503, 503, 480, 23, 24, false).Data);
        Assert.Equal(-2, BookingLoyaltyRules.ApplyDelta(505, 505, 480, 25, 23, false).Data);
        Assert.Equal(0, BookingLoyaltyRules.ApplyDelta(503, 503, 480, 23, 23, false).Data);
        Assert.False(BookingLoyaltyRules.ApplyDelta(23, 23, -1, 24, 23, false).IsSuccess);
        Assert.False(BookingLoyaltyRules.ApplyDelta(24, 23, 0, 23, 23, false).IsSuccess);
        Assert.False(BookingLoyaltyRules.ApplyDelta(1, 1, 1, 0, 0, true).IsSuccess);
        Assert.False(BookingLoyaltyRules.ApplyDelta(int.MaxValue, int.MaxValue, int.MaxValue, 0, 1, false).IsSuccess);
    }

    [Fact]
    public void TierSelectionUsesThresholdsAndNeverDowngrades()
    {
        (int, int)[] tiers = [(4, 0), (3, 500), (1, 1500)];
        Assert.Equal(4, BookingLoyaltyRules.SelectTier(0, 4, tiers).Data);
        Assert.Equal(3, BookingLoyaltyRules.SelectTier(500, 4, tiers).Data);
        Assert.Equal(1, BookingLoyaltyRules.SelectTier(1500, 4, tiers).Data);
        Assert.Equal(1, BookingLoyaltyRules.SelectTier(10, 1, tiers).Data);
        Assert.Equal(4, BookingLoyaltyRules.SelectTier(500, 4, [(4, 0), (3, 501)]).Data);
        Assert.False(BookingLoyaltyRules.SelectTier(1, 1, [(1, 1)]).IsSuccess);
    }

    [Fact]
    public void HashUsesCanonicalEvidenceAndOperationWithoutWritePreconditions()
    {
        var input = new BookingSettlement(new(7, "old", "test", Guid.NewGuid()), 0);
        var empty = input with { Evidence = new(false, " ", null, "", null, null),
            Mutation = input.Mutation with { RowVersion = "new", CorrelationId = Guid.NewGuid() } };
        string Hash(BookingSettlement request, SettlementOperation operation = SettlementOperation.CompleteBooking) =>
            BookingLifecycleRequest.HashSettlement(BookingLifecycleRequest.NormalizeSettlement(request), operation);
        Assert.Equal(Hash(input), Hash(empty));
        Assert.Null(BookingLifecycleRequest.ValidateSettlement(input, SettlementOperation.CompleteBooking));
        Assert.NotNull(BookingLifecycleRequest.ValidateSettlement(input with { Method = PaymentMethod.Cash }, SettlementOperation.CompleteBooking));
        var bank = input with { Amount = 10_000, Method = PaymentMethod.BankTransfer, Evidence = new(true, "970422", "1234", "Case  X", null, null) };
        Assert.Equal(Hash(bank), Hash(bank with { Evidence = bank.Evidence! with { AccountNumber = " 12-34 ", ReferenceCode = " Case  X " } }));
        Assert.NotEqual(Hash(bank), Hash(bank with { Evidence = bank.Evidence! with { ReferenceCode = "case  X" } }));
        Assert.NotEqual(Hash(bank), Hash(bank with { Method = PaymentMethod.Cash }));
        Assert.NotEqual(Hash(bank), Hash(bank, SettlementOperation.AdjustCompletedPayment));
        Assert.NotEqual(Hash(bank), Hash(bank with { Reason = "Correction" }));
    }
}

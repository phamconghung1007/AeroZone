using System.Globalization;
using AeroZone.Application.Abstractions;
using Xunit;

namespace AeroZone.UnitTests;

public sealed class SystemSettingRulesTests
{
    [Fact]
    public void EachRuleAcceptsContractBoundsAndRejectsOutsideBounds()
    {
        (string Key, int Min, int Max, int Step)[] contract =
        [
            ("DepositPercent", 0, 100, 1), ("MinDurationMinutes", 60, 60, 1), ("MaxDurationMinutes", 60, 1080, 30),
            ("DepositDeadlineHours", 1, 24, 1), ("FreeCancelHours", 1, 168, 1), ("NoShowGraceMinutes", 0, 120, 1),
            ("MaxPendingPerCustomer", 1, 20, 1), ("LoginMaxAttempts", 3, 10, 1), ("LoginLockoutMinutes", 1, 120, 1),
            ("BankTransferGraceMinutes", 0, 60, 1), ("MinOnlineLeadMinutes", 30, 1440, 30)
        ];
        Assert.Equal(contract.Length, SystemSettingRules.All.Count);
        foreach (var (key, min, max, step) in contract)
        {
            var rule = Assert.Single(SystemSettingRules.All, rule => rule.Key == key);
            Assert.Equal(key == "MinDurationMinutes", rule.ReadOnly);
            Assert.True(rule.TryParse(min.ToString(CultureInfo.InvariantCulture), out _));
            Assert.True(rule.TryParse(max.ToString(CultureInfo.InvariantCulture), out _));
            Assert.False(rule.TryParse((min - 1).ToString(CultureInfo.InvariantCulture), out _));
            Assert.False(rule.TryParse((max + 1).ToString(CultureInfo.InvariantCulture), out _));
            if (step > 1)
                Assert.False(rule.TryParse((min + 1).ToString(CultureInfo.InvariantCulture), out _));
        }
    }

    [Fact]
    public void SnapshotRequiresExactKeysAndInvariantNumericText()
    {
        var values = SystemSettingRules.All.ToDictionary(rule => rule.Key, rule => rule.Min.ToString(CultureInfo.InvariantCulture));
        values["DepositPercent"] = "25.75";
        Assert.Equal(25.75m, SystemSettingRules.Parse(values)!.DepositPercent);
        foreach (var invalid in new[] { "25,75", "25.751", "1e2", "1.2.3", ".5", "5.", " 25", "", "２５" })
        {
            values["DepositPercent"] = invalid;
            Assert.Null(SystemSettingRules.Parse(values));
        }
        values["DepositPercent"] = "0";
        values.Remove("LoginMaxAttempts");
        Assert.Null(SystemSettingRules.Parse(values));
        values["Unknown"] = "3";
        Assert.Null(SystemSettingRules.Parse(values));
    }
}

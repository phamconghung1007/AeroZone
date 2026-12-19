using AeroZone.Application.Abstractions;
using Microsoft.Extensions.Configuration;

namespace AeroZone.Infrastructure.Bookings;

internal sealed class FakeOnlineBankAccounts(IConfiguration configuration, bool allowFakeBankPayments)
{
    // The demo BIN is deliberately non-routable. Real provider validation belongs to a later gate.
    private const string DemoBin = "000000";

    internal bool Enabled => allowFakeBankPayments &&
        string.Equals(configuration["OnlineBankPayments:Mode"], "Fake", StringComparison.Ordinal);

    internal bool Matches(int branchId, OnlineBankRecipient recipient) => Enabled && recipient.Bin == DemoBin &&
        string.Equals(configuration[$"OnlineBankPayments:Accounts:{branchId}"], recipient.AccountNumber, StringComparison.Ordinal);
}

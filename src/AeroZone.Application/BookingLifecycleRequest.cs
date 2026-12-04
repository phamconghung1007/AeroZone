using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application;

public static class BookingLifecycleRequest
{
    public static byte[]? ParseVersion(string? version)
    {
        if (version is not { Length: 12 })
            return null;

        Span<byte> bytes = stackalloc byte[8];
        return Convert.TryFromBase64String(version, bytes, out var length) && length == bytes.Length &&
               string.Equals(version, Convert.ToBase64String(bytes), StringComparison.Ordinal)
            ? bytes.ToArray()
            : null;
    }

    // RowVersion is a precondition on a new mutation. The hash identifies the business request.
    public static string HashDeposit(int bookingId, decimal amount, PaymentMethod method, DepositEvidence? evidence = null) =>
        Hash(new
        {
            Version = 1, BookingId = bookingId, Amount = amount.ToString("G29", CultureInfo.InvariantCulture), Method = method.ToString(),
            OperatorVerified = evidence?.OperatorVerified ?? false, BankBin = evidence?.BankBin,
            AccountNumber = evidence?.AccountNumber, ReferenceCode = evidence?.ReferenceCode,
            ActualReceivedSecond = evidence?.ActualReceivedAt is { } time ? time.UtcTicks / TimeSpan.TicksPerSecond : (long?)null,
            BackdateReason = evidence?.BackdateReason
        });

    public static string HashCheckIn(int bookingId) => Hash(new { Version = 1, BookingId = bookingId });

    public static DepositEvidence? NormalizeEvidence(DepositEvidence? evidence) => evidence is null ? null : evidence with
    {
        BankBin = NullIfBlank(evidence.BankBin),
        AccountNumber = NormalizeAccountNumber(evidence.AccountNumber),
        ReferenceCode = NullIfBlank(evidence.ReferenceCode),
        BackdateReason = NullIfBlank(evidence.BackdateReason)
    };

    public static string? NormalizeAccountNumber(string? value) => value is null ? null :
        NullIfBlank(string.Concat(value.Trim().Where(c => c is not (' ' or '-'))));

    public static Error? ValidateEvidence(PaymentMethod method, DepositEvidence? evidence)
    {
        var validReference = evidence?.ReferenceCode is { Length: >= 1 and <= 100 } reference &&
                             reference.All(c => c is >= ' ' and <= '~');
        if (method == PaymentMethod.BankTransfer && (evidence is not { OperatorVerified: true, BankBin.Length: 6,
                AccountNumber.Length: >= 1 and <= 30 } || !evidence.BankBin.All(char.IsAsciiDigit) ||
                !evidence.AccountNumber.All(char.IsAsciiDigit) || !validReference))
            return new("PAY_BANK_EVIDENCE", "Cần đối chiếu chứng từ và xác nhận chính xác tài khoản nhận, mã giao dịch.", "referenceCode");
        if (method == PaymentMethod.Cash && (evidence?.BankBin is not null || evidence?.AccountNumber is not null))
            return new("VAL_FORMAT", "Ghi nhận tiền mặt không nhận thông tin tài khoản.", "paymentMethod");
        if (evidence?.ActualReceivedAt is not null && (!validReference || !evidence.OperatorVerified ||
                evidence.BackdateReason is not ("DelayedEntry" or "ReceiptReconciled")))
            return new("PAY_EVIDENCE_TIME", "Cần chứng từ đã đối chiếu và lý do ghi nhận khác thời điểm hiện tại.", "actualReceivedAt");
        if (evidence?.ActualReceivedAt is null && evidence?.BackdateReason is not null ||
            evidence?.ReferenceCode is not null && !validReference)
            return new("VAL_FORMAT", "Tham chiếu hoặc lý do không hợp lệ.", "referenceCode");
        return null;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}

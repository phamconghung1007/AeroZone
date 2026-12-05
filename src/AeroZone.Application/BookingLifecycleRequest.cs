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

    public static BookingSettlement NormalizeSettlement(BookingSettlement request) => request with
    {
        Evidence = NormalizeEvidence(request.Evidence),
        Reason = NullIfBlank(request.Reason)
    };

    public static string HashSettlement(BookingSettlement request, SettlementOperation operation) => Hash(new
    {
        Version = 1, Operation = operation.ToString(), request.Mutation.BookingId,
        Payment = request.Method is { } method ? HashDeposit(request.Mutation.BookingId, request.Amount, method, request.Evidence) : null,
        request.Reason
    });

    public static Error? ValidateSettlement(BookingSettlement request, SettlementOperation operation)
    {
        if (!Enum.IsDefined(operation))
            return new("VAL_FORMAT", "Thao tác quyết toán không hợp lệ.");
        var adjustment = operation == SettlementOperation.AdjustCompletedPayment;
        if (!adjustment && request.Amount == 0)
            return request.Method is null && request.Reason is null &&
                   request.Evidence is null or { OperatorVerified: false, BankBin: null, AccountNumber: null,
                       ReferenceCode: null, ActualReceivedAt: null, BackdateReason: null }
                ? null : new("VAL_FORMAT", "Hoàn tất không thu thêm không nhận thông tin thanh toán.");
        if ((BookingLifecycleRules.ValidateDepositInput(request.Amount, request.Method.GetValueOrDefault()) ??
             ValidateEvidence(request.Method.GetValueOrDefault(), request.Evidence)) is { } error)
            return error;
        if (adjustment && (request.Reason is not { Length: >= 1 and <= 250 } reason || reason.Any(char.IsControl) ||
                request.Evidence is not { OperatorVerified: true, ReferenceCode: not null }))
            return new("PAY_ADJUSTMENT_EVIDENCE", "Cần đối chiếu chứng từ, nhập tham chiếu và lý do điều chỉnh.", "reason");
        return !adjustment && request.Reason is not null
            ? new("VAL_FORMAT", "Lý do điều chỉnh chỉ dành cho đơn đã hoàn tất.", "reason") : null;
    }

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

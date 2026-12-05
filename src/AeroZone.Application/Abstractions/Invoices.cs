using AeroZone.Application.Common;
using AeroZone.Domain;

namespace AeroZone.Application.Abstractions;

public enum InvoiceFormat { A5 = 1, Thermal80 }

public sealed record InvoicePayment(PaymentType Type, PaymentMethod Method, decimal Amount, DateTime Time, string? ReferenceSuffix);

public sealed record InvoiceDto(int BookingId, string BookingCode, BookingStatus Status, int BranchId, string Branch, string Address,
    string Hotline, string Court, DateTime Start, DateTime End, string Contact, string? PhoneSuffix, int PriceRevision,
    IReadOnlyList<BookingBlockSnapshot> PriceBlocks, decimal OriginalAmount, decimal Rounding, decimal DiscountPercent,
    decimal DiscountAmount, decimal FinalAmount, decimal DepositAmount, decimal DepositPercent,
    IReadOnlyList<InvoicePayment> Payments, decimal Received, decimal Refunded, decimal Paid, decimal Reserved,
    decimal Remaining, decimal? RetainedAfterRefunds, string Operator, DateTime AsOf, string RowVersion,
    InvoiceFormat Format);

public interface IInvoiceService
{
    Task<Result<InvoiceDto>> PreviewInvoiceAsync(int bookingId, InvoiceFormat format, CancellationToken ct);
    Task<Result<ReversalResult>> PrintAsync(BookingMutation request, InvoiceFormat format, decimal? previewReserved, CancellationToken ct);
    Task<Result<ReversalResult>> RecoverPrintAsync(int bookingId, string key, CancellationToken ct);
}

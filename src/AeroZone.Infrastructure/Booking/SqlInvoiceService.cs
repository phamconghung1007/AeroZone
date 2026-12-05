using System.Globalization;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Bookings.BookingReads;

namespace AeroZone.Infrastructure.Bookings;

internal sealed partial class SqlBookingReversals
{
    private const string PrintOperation = "PrintInvoice";

    public Task<Result<InvoiceDto>> PreviewInvoiceAsync(int bookingId, InvoiceFormat format, CancellationToken ct) =>
        !Enum.IsDefined(format) ? FailAsync<InvoiceDto>(Invalid) :
        ReadAsync(new(new(bookingId, null), null), BookingChannel.Counter, false,
            (db, actor, location) => ReadInvoiceAsync(db, actor, location, format, LocalSecond(clock.Now), ct), ct);

    public Task<Result<ReversalResult>> PrintAsync(BookingMutation request, InvoiceFormat format, decimal? previewReserved, CancellationToken ct)
    {
        if (!Enum.IsDefined(format))
            return FailAsync<ReversalResult>(Invalid);
        return ExecuteAsync(new(new(request.BookingId, null), null), BookingChannel.Counter, PrintOperation, request.RequestKey,
            request.RowVersion, request.CorrelationId, new
            {
                request.BookingId, Format = format, Reserved = previewReserved?.ToString("G29", CultureInfo.InvariantCulture)
            }, async (db, actor, location, version, now) =>
            {
                var document = await ReadInvoiceAsync(db, actor, location, format, now, ct);
                if (document.Data is not { } invoice)
                    return Result<ReversalReceipt>.Fail(document.Error!);
                if (!ManagementStore.SameVersion(Convert.FromBase64String(invoice.RowVersion), version) ||
                    previewReserved is not null && invoice.Reserved != previewReserved)
                    return Result<ReversalReceipt>.Fail(Stale);
                var id = invoice.BookingId.ToString(CultureInfo.InvariantCulture);
                var previous = await db.AuditLogs.CountAsync(x => x.Action == "Invoice.Print" && x.Outcome == AuditOutcome.Succeeded &&
                    x.EntityType == "Invoice" && x.EntityId == id, ct);
                return Result<ReversalReceipt>.Ok(new(PrintOperation, invoice.BookingId, null, null, null, null,
                    0, now, PrintNumber: checked(previous + 1), PrintFormat: format, PrintRowVersion: invoice.RowVersion,
                    PrintReserved: invoice.Reserved.ToString("0", CultureInfo.InvariantCulture)));
            }, ct);
    }

    public Task<Result<ReversalResult>> RecoverPrintAsync(int bookingId, string key, CancellationToken ct) =>
        BookingRequest.IsValidKey(key) ? RecoverCoreAsync(new(new(bookingId, null), null), BookingChannel.Counter,
            PrintOperation, key, null, ct) : FailAsync<ReversalResult>(Invalid);

    private static async Task<Result<InvoiceDto>> ReadInvoiceAsync(AppDbContext db, User actor, Location location,
        InvoiceFormat format, DateTime now, CancellationToken ct)
    {
        var booking = await db.Bookings.AsNoTracking().SingleAsync(x => x.Id == location.Source.BookingId, ct);
        var branch = await db.Branches.AsNoTracking().SingleAsync(x => x.Id == location.BranchId, ct);
        var court = await db.Courts.AsNoTracking().SingleAsync(x => x.Id == booking.CourtId, ct);
        var blocks = await db.BookingPriceDetails.AsNoTracking()
            .Where(x => x.BookingId == booking.Id && x.IsCurrent && x.Revision == booking.PriceRevision)
            .OrderBy(x => x.StartTime)
            .Select(x => new BookingBlockSnapshot(x.StartTime, x.EndTime, x.PricePerHour, x.Amount)).ToArrayAsync(ct);
        if (!InvoiceRules.ValidPriceSnapshot(booking.StartTime, booking.EndTime, blocks, booking.OriginalAmount,
            booking.DiscountPercent, booking.FinalAmount))
            return Result<InvoiceDto>.Fail(Invalid);

        var (balance, paid) = await BookingBalanceAsync(db, booking, ct);
        if (!BookingReversalRules.ValidBalance(balance, paid))
            return Result<InvoiceDto>.Fail(BookingLifecycleRules.InvalidLedger);
        var payments = await db.Payments.AsNoTracking().Where(x => x.BookingId == booking.Id)
            .OrderBy(x => x.PaymentTime).ThenBy(x => x.Id)
            .Select(x => new { x.PaymentType, x.PaymentMethod, x.Amount, x.PaymentTime, x.ReferenceCode }).ToArrayAsync(ct);
        var received = payments.Where(x => x.PaymentType != PaymentType.Refund).Sum(x => x.Amount);
        var refunded = payments.Where(x => x.PaymentType == PaymentType.Refund).Sum(x => x.Amount);
        return Result<InvoiceDto>.Ok(new(booking.Id, booking.BookingCode, booking.Status, branch.Id, branch.Name, branch.Address,
            branch.Phone, court.Name, booking.StartTime, booking.EndTime, booking.ContactName, Suffix(booking.ContactPhone),
            booking.PriceRevision, blocks, booking.OriginalAmount, booking.OriginalAmount - blocks.Sum(x => x.Amount),
            booking.DiscountPercent, booking.OriginalAmount - booking.FinalAmount, booking.FinalAmount, booking.DepositAmount,
            booking.DepositPercentSnapshot, payments.Select(x =>
                new InvoicePayment(x.PaymentType, x.PaymentMethod, x.Amount, x.PaymentTime, Suffix(x.ReferenceCode))).ToArray(),
            received, refunded, paid, balance.ReservedRefund, InvoiceRules.Remaining(booking.Status, balance),
            booking.Status is BookingStatus.Cancelled or BookingStatus.NoShow ? balance.NetPaid : null,
            actor.FullName, now, Convert.ToBase64String(booking.RowVersion), format));
    }

    private static string? Suffix(string? value) =>
        string.IsNullOrEmpty(value) ? null : "••••" + (value.Length > 4 ? value[^4..] : "");
}

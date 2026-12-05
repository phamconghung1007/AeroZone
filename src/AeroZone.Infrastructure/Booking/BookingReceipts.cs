using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Bookings.BookingReads;

namespace AeroZone.Infrastructure.Bookings;

internal static class BookingReceipts
{
    private const string Operation = "CreateBooking";
    internal const string UniqueIndex = "UX_AuditLogs_ActorKey_Operation_RequestKey";
    internal static readonly Error OutcomeUnknown = new("BKG_COMMIT_UNKNOWN",
        "Chưa xác định được kết quả. Hãy thử lại với cùng khóa yêu cầu.");
    internal static readonly Error Conflict = new("IDEMPOTENCY_CONFLICT", "Khóa yêu cầu đã được dùng cho dữ liệu khác.");
    internal static readonly Error InvalidReceipt = new("BKG_INVALID_STATE", "Chưa thể đọc kết quả đặt sân.");

    internal sealed record ReceiptScope(string ActorKey, string Operation, string Key, string Hash, string Resource)
    {
        internal static ReceiptScope Create(int actorId, string key, string hash, string operation = BookingReceipts.Operation)
        {
            var actorKey = $"U:{actorId.ToString(CultureInfo.InvariantCulture)}";
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes($"{actorKey}|{operation}|{key}")));
            return new(actorKey, operation, key, hash, $"AeroZone:Receipt:{digest}");
        }

        internal void Attach(AuditLog audit, int bookingId, int? paymentId = null)
        {
            audit.ActorKey = ActorKey;
            audit.Operation = Operation;
            audit.RequestKey = Key;
            audit.RequestHash = Hash;
            audit.ResultJson = paymentId is int id
                ? JsonSerializer.Serialize(new PaymentReceiptResult(bookingId, id))
                : JsonSerializer.Serialize(new ReceiptResult(bookingId));
        }

        internal void Attach(AuditLog audit, SettlementReceipt receipt)
        {
            Attach(audit, receipt.BookingId, receipt.PaymentId);
            audit.ResultJson = JsonSerializer.Serialize(receipt);
        }

        internal void AttachResult<T>(AuditLog audit, T result)
        {
            audit.ActorKey = ActorKey;
            audit.Operation = Operation;
            audit.RequestKey = Key;
            audit.RequestHash = Hash;
            audit.ResultJson = JsonSerializer.Serialize(result);
        }
    }

    internal static async Task<Result<CreatedBooking>?> FindAsync(AppDbContext db, User actor, ReceiptScope scope, CancellationToken ct,
        bool verifyHash = true)
    {
        var receipt = await ReadAsync(db, scope, ct);
        if (receipt is null)
            return null;

        ReceiptResult? result;
        try
        {
            result = receipt.ResultJson is { Length: > 0 and <= 64 } json ? JsonSerializer.Deserialize<ReceiptResult>(json) : null;
        }
        catch (JsonException)
        {
            return Result<CreatedBooking>.Fail(InvalidReceipt);
        }
        if (receipt.UserId != actor.Id || receipt.Outcome != AuditOutcome.Succeeded || receipt.EntityType != "Booking" ||
            result is not { BookingId: > 0 } || receipt.EntityId != result.BookingId.ToString(CultureInfo.InvariantCulture))
            return Result<CreatedBooking>.Fail(InvalidReceipt);

        var stored = await (
            from booking in db.Bookings.AsNoTracking()
            join court in db.Courts.AsNoTracking() on booking.CourtId equals court.Id
            join branch in db.Branches.AsNoTracking() on court.BranchId equals branch.Id
            where booking.Id == result.BookingId &&
                (actor.Role == Role.Admin ||
                 (actor.Role == Role.Manager || actor.Role == Role.Staff) && branch.Id == actor.BranchId ||
                 actor.Role == Role.Customer && OwnedCustomer(db, actor.Id).Any(customer => customer.Id == booking.CustomerId))
            select new { Booking = booking, Court = new BookingCourt(court.Id, court.Name, court.CourtType, branch.Id, branch.Name) })
            .SingleOrDefaultAsync(ct);
        if (stored is null)
            return Result<CreatedBooking>.Fail(Forbidden);
        if (verifyHash && !string.Equals(receipt.RequestHash, scope.Hash, StringComparison.Ordinal))
            return Result<CreatedBooking>.Fail(Conflict);

        var blocks = await db.BookingPriceDetails.AsNoTracking()
            .Where(x => x.BookingId == stored.Booking.Id && x.Revision == stored.Booking.PriceRevision && x.IsCurrent)
            .OrderBy(x => x.StartTime)
            .Select(x => new BookingBlockSnapshot(x.StartTime, x.EndTime, x.PricePerHour, x.Amount))
            .ToArrayAsync(ct);
        return blocks.Length == 0 ? Result<CreatedBooking>.Fail(InvalidReceipt)
            : Result<CreatedBooking>.Ok(Snapshot(stored.Booking, stored.Court, blocks, isReplay: true));
    }

    internal static CreatedBooking Snapshot(Booking booking, BookingCourt court, IEnumerable<BookingBlockSnapshot> blocks, bool isReplay)
    {
        var times = new BookingTimes(booking.StartTime, booking.EndTime);
        var dayType = times.Start.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? DayType.Weekend : DayType.Weekday;
        var quote = new BookingQuoteSnapshot(times, dayType, blocks.ToArray(), booking.OriginalAmount, booking.DiscountPercent,
            booking.FinalAmount, booking.DepositPercentSnapshot, booking.DepositAmount);
        return new(booking.Id, booking.BookingCode, booking.Status, booking.Channel,
            new(court, quote, booking.PriceRevision), booking.DepositDeadlineAt, booking.HoldExpiresAt, isReplay);
    }

    internal static Task<StoredReceipt?> ReadAsync(AppDbContext db, ReceiptScope scope, CancellationToken ct)
    {
        // The transaction owns this receipt's application lock. Avoid a Serializable gap lock on a
        // missing filtered-index entry that could block different keys. This read still requires committed data.
        var actorKey = new SqlParameter("@actorKey", SqlDbType.VarChar, 80) { Value = scope.ActorKey };
        var operation = new SqlParameter("@operation", SqlDbType.VarChar, 80) { Value = scope.Operation };
        var requestKey = new SqlParameter("@requestKey", SqlDbType.VarChar, 64) { Value = scope.Key };
        return db.AuditLogs.FromSqlInterpolated($"""
            SELECT * FROM dbo.AuditLogs WITH
                (READCOMMITTEDLOCK, FORCESEEK (UX_AuditLogs_ActorKey_Operation_RequestKey (ActorKey, Operation, RequestKey)))
            WHERE [ActorKey] = {actorKey} AND [Operation] = {operation}
                AND [RequestKey] = {requestKey} AND [RequestKey] IS NOT NULL
            """).AsNoTracking().Select(x => new StoredReceipt(x.UserId, x.Outcome, x.EntityType, x.EntityId, x.RequestHash, x.ResultJson))
            .SingleOrDefaultAsync(ct);
    }

    internal sealed record StoredReceipt(int? UserId, AuditOutcome Outcome, string EntityType, string? EntityId,
        string? RequestHash, string? ResultJson);
    private sealed record ReceiptResult(int BookingId);
    internal sealed record PaymentReceiptResult(int BookingId, int? PaymentId);
    internal sealed record SettlementReceipt(int BookingId, int? PaymentId, int? PointId, DateTime? CompletionTime,
        int? PreviousTierId, int? AwardedTierId);
}

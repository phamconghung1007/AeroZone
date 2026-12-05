using System.Globalization;
using System.Text.Json;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Persistence.Seeding.DatabaseSchemaVerifier;

namespace AeroZone.Infrastructure.Persistence.Seeding;

public sealed partial class DatabaseVerifier
{
    private static async Task VerifySettlementAsync(AppDbContext db, List<Customer> customers, List<PointTransaction> points,
        CancellationToken ct)
    {
        Require(customers.All(x => x.TotalPoints >= 0) &&
            points.Where(x => x.BookingId is null).GroupBy(x => x.CustomerId).All(g => g.Sum(x => (long)x.Points) >= 0),
            "A customer point balance or nonbooking balance is negative.");
        Require(points.All(x => x.Kind switch
        {
            PointTransactionKind.Opening => x.BookingId is null && x.Points > 0,
            PointTransactionKind.Manual => x.BookingId is null && x.Points != 0,
            PointTransactionKind.Award => x.BookingId is > 0 && x.Points > 0,
            PointTransactionKind.Adjustment => x.BookingId is > 0 && x.Points != 0,
            _ => false
        }) && points.Select(x => x.AdjustmentKey).Distinct(StringComparer.Ordinal).Count() == points.Count &&
            points.Where(x => x.Kind == PointTransactionKind.Award).GroupBy(x => x.BookingId).All(x => x.Count() == 1),
            "A point entry has an invalid source, amount or duplicate key.");

        var bookings = await db.Bookings.AsNoTracking().Select(x => new
        {
            x.Id, x.CustomerId, x.Status, x.CreatedAt, x.CheckedInAt, x.CompletedAt, x.PaidAmount, x.FinalAmount
        }).ToDictionaryAsync(x => x.Id, ct);
        var anonymous = customers.Single(x => x.IsWalkIn).Id;
        var bookingLedger = points.Where(x => x.BookingId is not null).ToLookup(x => x.BookingId!.Value);
        Require(bookingLedger.All(g => bookings.TryGetValue(g.Key, out var owner) &&
            owner.Status == BookingStatus.Completed && g.All(x => x.CustomerId == owner.CustomerId)),
            "A booking point entry has a mismatched customer or booking state.");
        foreach (var booking in bookings.Values)
        {
            Require(booking.Status is BookingStatus.CheckedIn or BookingStatus.Completed
                    ? booking.CheckedInAt is { } arrival && arrival >= booking.CreatedAt &&
                      (booking.Status == BookingStatus.Completed
                          ? booking.CompletedAt is { } completed && completed >= arrival : booking.CompletedAt is null)
                    : booking.CheckedInAt is null && booking.CompletedAt is null, "Invalid booking lifecycle timestamps.");
            var expected = booking.Status == BookingStatus.Completed && booking.CustomerId != anonymous
                ? decimal.Floor(Math.Min(booking.PaidAmount, booking.FinalAmount) / 10_000m) : 0m;
            Require(expected >= 0 && expected <= int.MaxValue && bookingLedger[booking.Id].Sum(x => (long)x.Points) == expected,
                "A booking point ledger differs from the completed booking's current contribution.");
        }

        var receipts = await db.AuditLogs.AsNoTracking().Where(x => x.Operation == "CompleteBooking" ||
            x.Operation == "AdjustCompletedPayment").Select(x => new
            {
                x.UserId, x.ActorKey, x.Outcome, x.Operation, x.EntityType, x.EntityId, x.ResultJson
            }).ToArrayAsync(ct);
        if (receipts.Length == 0)
            return;

        var payments = await db.Payments.AsNoTracking().Where(x => x.PaymentType == PaymentType.Final)
            .Select(x => new { x.Id, x.BookingId, x.CreatedByUserId, x.BankTransactionId }).ToDictionaryAsync(x => x.Id, ct);
        var pointById = points.ToDictionary(x => x.Id);
        var referencedPayments = new HashSet<int>();
        var referencedPoints = new HashSet<int>();
        var completions = new HashSet<int>();
        foreach (var audit in receipts)
        {
            SettlementResult? result = null;
            try
            {
                if (audit.ResultJson is { Length: > 0 and <= 256 } json)
                    result = JsonSerializer.Deserialize<SettlementResult>(json);
            }
            catch (JsonException) { /* Invalid receipt details are deliberately omitted. */ }

            var actor = audit.UserId.GetValueOrDefault();
            Require(result is { BookingId: > 0 } && audit.EntityType == "Booking" && audit.Outcome == AuditOutcome.Succeeded &&
                actor > 0 && audit.ActorKey == FormattableString.Invariant($"U:{actor}") &&
                audit.EntityId == result.BookingId.ToString(CultureInfo.InvariantCulture), "Invalid settlement receipt.");
            Require(bookings.TryGetValue(result!.BookingId, out var booking), "A settlement receipt has no booking.");
            var adjustment = audit.Operation == "AdjustCompletedPayment";
            Require(adjustment
                    ? result is { PaymentId: > 0, CompletionTime: null } && booking!.CompletedAt is not null
                    : result.CompletionTime is { } time
                        ? time == booking!.CompletedAt && completions.Add(booking.Id)
                        : result is { PaymentId: > 0, PointId: null },
                "A settlement result does not match its lifecycle operation.");
            Require(result.PaymentId is not int paymentId || payments.TryGetValue(paymentId, out var payment) &&
                payment.BookingId == result.BookingId && payment.CreatedByUserId == actor &&
                payment.BankTransactionId is null && referencedPayments.Add(paymentId),
                "A settlement receipt lacks a unique matching manual Final payment.");
            Require(result.PointId is not int pointId || pointById.TryGetValue(pointId, out var point) &&
                point.BookingId == result.BookingId && point.CreatedByUserId == actor &&
                point.Kind == (adjustment ? PointTransactionKind.Adjustment : PointTransactionKind.Award) &&
                referencedPoints.Add(pointId), "A settlement receipt lacks a unique matching point transaction.");
        }
    }

    private sealed record SettlementResult(int BookingId, int? PaymentId, int? PointId, DateTime? CompletionTime);
}

using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Bookings.BookingReads;
using static AeroZone.Infrastructure.Bookings.BookingReceipts;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Bookings;

internal sealed partial class SqlBookingService
{
    public async Task<Result<WalkInAvailability>> ReadWalkInAsync(int branchId, int durationMinutes, CancellationToken ct)
    {
        if (branchId <= 0 || durationMinutes is < 60 or > 1080 || durationMinutes % 30 != 0)
            return Result<WalkInAvailability>.Fail(Invalid);
        await using var db = await store.OpenAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            await LockConfigurationAsync(db, ct);
            var instant = clock.Now;
            var now = LocalSecond(instant);
            var actor = await ActorAsync(store, db, BookingChannel.Counter, now, ct);
            if (actor is null || !ManagementStore.InBranch(actor, branchId))
                return Result<WalkInAvailability>.Fail(Forbidden);
            var settings = await SettingsAsync(db, ct);
            if (settings is null)
                return Result<WalkInAvailability>.Fail(InvalidSettings);
            if (DateOnly.FromDateTime(now) == DateOnly.MaxValue)
                return Result<WalkInAvailability>.Fail(Invalid);
            var start = BookingTimeRules.WalkInStart(now);
            var time = BookingTimeRules.NormalizeWalkIn(start.AddMinutes(durationMinutes), instant, settings);
            if (time.Data is not { } interval)
                return Result<WalkInAvailability>.Fail(time.Error!);
            var courts = await Courts(db, actor, branchId, null).ToArrayAsync(ct);
            var bookings = courts.Length == 0 ? [] : await OccupancyAsync(db, interval.OperatingDate, courts.Select(x => x.Id).ToArray(), ct);
            return Result<WalkInAvailability>.Ok(new(now, new(interval.Start, interval.End), courts.Select(court =>
            {
                var occupancy = BookingOccupancyRules.Validate(court.Id, interval, bookings);
                return new WalkInCourt(court, occupancy.IsSuccess ? null : occupancy.Error);
            }).ToArray()));
        }
        catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsTransient(error))
        {
            return Result<WalkInAvailability>.Fail(Concurrency);
        }
    }

    public Task<Result<BookingPreview>> PreviewWalkInAsync(WalkInSlot slot, CounterCustomerSelection? customer, CancellationToken ct) =>
        PreviewAsync(new(slot.CourtId, new(slot.ConfirmedStart, slot.End)), customer, BookingChannel.Counter, ct, walkIn: true);

    public Task<Result<CreatedBooking>> CreateWalkInAsync(WalkInSlot slot, CounterCustomerSelection? customer,
        BookingContact contact, string requestKey, Guid correlationId, CancellationToken ct) =>
        CreateAsync(new(slot.CourtId, new(slot.ConfirmedStart, slot.End)), customer,
            customer is null && string.IsNullOrWhiteSpace(contact.Name) ? contact with { Name = "Khách lẻ" } : contact,
            BookingChannel.Counter, requestKey, correlationId, ct, walkIn: true);

    public async Task<Result<CreatedBooking>> RecoverWalkInAsync(string key, CancellationToken ct)
    {
        if (!BookingRequest.IsValidKey(key))
            return Result<CreatedBooking>.Fail(Invalid);
        if (current.Identity is not { Role: Role.Admin or Role.Manager or Role.Staff } identity)
            return Result<CreatedBooking>.Fail(Forbidden);
        await using var db = await store.OpenAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        try
        {
            var scope = ReceiptScope.Create(identity.Id, key, "", "CreateWalkInBooking");
            await LockAsync(db, [scope.Resource, ManagementStore.Resource("User", identity.Id)], ct);
            var actor = await ActorAsync(store, db, BookingChannel.Counter, LocalSecond(clock.Now), ct);
            return actor is null ? Result<CreatedBooking>.Fail(Forbidden)
                : await FindAsync(db, actor, scope, ct, verifyHash: false) ?? Result<CreatedBooking>.Fail(OutcomeUnknown);
        }
        catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
        {
            return Result<CreatedBooking>.Fail(OutcomeUnknown);
        }
    }

    private static Result<BookingInterval> ValidateTime(BookingSlot slot, BookingChannel channel, DateTimeOffset now,
        SettingsSnapshot settings, bool walkIn)
    {
        if (!walkIn)
            return BookingTimeRules.Validate(slot.Times.Start, slot.Times.End, channel, now, settings);
        if (slot.Times.Start != BookingTimeRules.WalkInStart(LocalSecond(now)))
            return Result<BookingInterval>.Fail(new("BKG_WALKIN_CHANGED", "Giờ nhận sân đã đổi. Hãy kiểm tra và xác nhận lại."));
        return BookingTimeRules.NormalizeWalkIn(slot.Times.End, now, settings);
    }

    private static Task<Customer?> ReadWalkInSingletonAsync(AppDbContext db, CancellationToken ct) =>
        db.Customers.AsNoTracking().SingleOrDefaultAsync(x => x.IsWalkIn && x.IsActive && x.TotalPoints == 0 &&
            x.UserId == null && x.Email == null && x.PhoneNumber == null && x.OriginBranchId == null &&
            db.MembershipTiers.Any(tier => tier.Id == x.MembershipTierId && tier.MinPoints == 0), ct);

    internal static string HashPayload<T>(T payload) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Payload = payload })));

    internal static string SequenceResource(DateOnly date) =>
        $"AeroZone:BookingCodeSequence:{date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}";

    // The caller owns the per-date application lock, including when the sequence row does not exist.
    internal static async Task<Result<string>> AllocateCodeAsync(AppDbContext db, DateOnly date, CancellationToken ct)
    {
        var sequence = await db.BookingCodeSequences.FromSqlInterpolated($"""
            SELECT * FROM dbo.BookingCodeSequences WITH (READCOMMITTEDLOCK)
            WHERE BookingDate = {date}
            """).SingleOrDefaultAsync(ct);
        if (sequence is null)
        {
            sequence = new BookingCodeSequence { BookingDate = date };
            db.BookingCodeSequences.Add(sequence);
        }
        if (sequence.LastSequence >= 999_999_999)
            return Result<string>.Fail(new("BKG_INVALID_STATE", "Đã hết mã đặt sân cho ngày chơi này."));
        sequence.LastSequence++;
        await db.SaveChangesAsync(ct);
        return Result<string>.Ok($"BK{date.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{sequence.LastSequence.ToString("D3", CultureInfo.InvariantCulture)}");
    }

    internal static async Task InsertBookingAsync(AppDbContext db, Booking booking, BookingPriceQuote quote, CancellationToken ct)
    {
        db.Bookings.Add(booking);
        await db.SaveChangesAsync(ct);
        db.BookingPriceDetails.AddRange(quote.Blocks.Select(x => new BookingPriceDetail
        {
            BookingId = booking.Id, StartTime = x.Start, EndTime = x.End, PricePerHour = x.PricePerHour,
            Amount = x.Amount, Revision = 1, IsCurrent = true
        }));
        await db.SaveChangesAsync(ct);
    }
}

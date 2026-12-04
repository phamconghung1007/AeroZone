using System.Data;
using System.Globalization;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using static AeroZone.Infrastructure.Bookings.BookingReads;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Bookings;

internal sealed class SqlBookingService(ManagementStore store, ICurrentUser current, IClock clock,
    ExactPhoneSelectionProofs selectionProofs) : IBookingService
{
    private const string Action = "Booking.Created";
    private const int MaximumSequence = 999_999_999;
    private static readonly Error Concurrency = new("BKG_CONCURRENCY", "Khung giờ vừa thay đổi. Vui lòng kiểm tra lại.");
    private static readonly Error WriteFailed = new("BKG_INVALID_STATE", "Chưa thể lưu đơn đặt sân.");

    public Task<Result<BookingPreview>> PreviewCounterAsync(BookingSlot slot, CounterCustomerSelection customer, CancellationToken ct) =>
        PreviewAsync(slot, customer, BookingChannel.Counter, ct);

    public Task<Result<BookingPreview>> PreviewOnlineAsync(BookingSlot slot, CancellationToken ct) =>
        PreviewAsync(slot, null, BookingChannel.Online, ct);

    public Task<Result<CreatedBooking>> CreateCounterAsync(BookingSlot slot, CounterCustomerSelection customer,
        BookingContact contact, Guid correlationId, CancellationToken ct) =>
        CreateAsync(slot, customer, contact, BookingChannel.Counter, correlationId, ct);

    public Task<Result<CreatedBooking>> CreateOnlinePayAtCounterAsync(BookingSlot slot, BookingContact contact,
        Guid correlationId, CancellationToken ct) =>
        CreateAsync(slot, null, contact, BookingChannel.Online, correlationId, ct);

    private async Task<Result<BookingPreview>> PreviewAsync(BookingSlot slot, CounterCustomerSelection? selection,
        BookingChannel channel, CancellationToken ct)
    {
        if (!ValidSlot(slot, selection, channel))
            return Result<BookingPreview>.Fail(Invalid);
        await using var db = await store.OpenAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            await LockConfigurationAsync(db, ct);
        }
        catch (SqlException exception) when (!ct.IsCancellationRequested && exception.Number is 1205 or 1222 or 51020)
        {
            return Result<BookingPreview>.Fail(Concurrency);
        }
        var now = clock.Now;
        var actor = await ActorAsync(store, db, channel, LocalSecond(now), ct);
        if (actor is null)
            return Result<BookingPreview>.Fail(Forbidden);
        var court = await Courts(db, actor, null, slot.CourtId).SingleOrDefaultAsync(ct);
        if (court is null)
            return Result<BookingPreview>.Fail(Unavailable);
        var customer = await ReadCustomerAsync(db, actor, selection, channel, now, ct);
        if (customer is null)
            return Result<BookingPreview>.Fail(Forbidden);
        var settings = await SettingsAsync(db, ct);
        return settings is null
            ? Result<BookingPreview>.Fail(InvalidSettings)
            : await QuoteAsync(db, slot, court, customer, settings, now, channel, ct);
    }

    private async Task<Result<CreatedBooking>> CreateAsync(BookingSlot slot, CounterCustomerSelection? selection,
        BookingContact contact, BookingChannel channel, Guid correlationId, CancellationToken ct)
    {
        Result<CreatedBooking> result;
        var commitStarted = false;
        try
        {
            result = await CreateInTransactionAsync();
        }
        catch (Exception error) when (!commitStarted && !ct.IsCancellationRequested && error is DbUpdateException or SqlException)
        {
            var sql = (error as SqlException) ?? error.InnerException as SqlException;
            result = Result<CreatedBooking>.Fail(sql?.Number is 1205 or 1222 or 2601 or 2627 or 51020 ? Concurrency : WriteFailed);
        }

        if (result.Error is { } failure)
        {
            await using var auditDb = await store.OpenAsync(ct);
            var actor = current.Identity is { } identity
                ? await auditDb.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == identity.Id, ct) : null;
            store.Record(auditDb, actor, Action, null, correlationId, after: new { Reason = failure.Code },
                outcome: failure == Forbidden ? AuditOutcome.Denied : AuditOutcome.Failed, now: LocalSecond(clock.Now));
            await auditDb.SaveChangesAsync(ct);
        }
        return result;

        async Task<Result<CreatedBooking>> CreateInTransactionAsync()
        {
            if (!ValidSlot(slot, selection, channel))
                return Result<CreatedBooking>.Fail(Invalid);
            await using var db = await store.OpenAsync(ct);
            var identity = current.Identity;
            if (identity is null ||
                (channel == BookingChannel.Online ? identity.Role != Role.Customer :
                    identity.Role is not (Role.Admin or Role.Manager or Role.Staff)))
                return Result<CreatedBooking>.Fail(Forbidden);

            // Candidate IDs are read before the transaction, and confer no authorization.
            var limitedToBranch = identity.Role is Role.Manager or Role.Staff;
            var branchId = await db.Courts.AsNoTracking().Where(x => x.Id == slot.CourtId &&
                    (!limitedToBranch || x.BranchId == identity.BranchId))
                .Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);
            if (branchId is null)
                return Result<CreatedBooking>.Fail(limitedToBranch ? Forbidden : Unavailable);
            var customerId = channel == BookingChannel.Online
                ? await OwnedCustomer(db, identity.Id).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct)
                : selection!.CustomerId;
            if (customerId is null)
                return Result<CreatedBooking>.Fail(Forbidden);

            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await LockConfigurationAsync(db, ct);
            await LockAsync(db, [ManagementStore.Resource("User", identity.Id)], ct);
            await LockAsync(db, [ManagementStore.Resource("Branch", branchId.Value)], ct, shared: true);
            await LockAsync(db, [ManagementStore.Resource("Customer", customerId.Value)], ct);
            await LockAsync(db, [ManagementStore.Resource("Court", slot.CourtId)], ct);

            var now = clock.Now;
            var actor = await ActorAsync(store, db, channel, LocalSecond(now), ct);
            if (actor is null || actor.Id != identity.Id ||
                channel == BookingChannel.Counter && !ManagementStore.InBranch(actor, branchId.Value))
                return Result<CreatedBooking>.Fail(Forbidden);
            var court = await Courts(db, actor, branchId, slot.CourtId).SingleOrDefaultAsync(ct);
            if (court is null)
                return Result<CreatedBooking>.Fail(Unavailable);
            var customer = await ReadCustomerAsync(db, actor, selection, channel, clock.Now, ct);
            if (customer is null || customer.Id != customerId.Value)
                return Result<CreatedBooking>.Fail(Forbidden);
            var settings = await SettingsAsync(db, ct);
            if (settings is null)
                return Result<CreatedBooking>.Fail(InvalidSettings);
            var validatedContact = ValidateContact(contact, channel);
            if (validatedContact.Data is not { } snapshot)
                return Result<CreatedBooking>.Fail(validatedContact.Error!);

            var priced = await QuoteAsync(db, slot, court, customer, settings, clock.Now, channel, ct);
            if (priced.Data is not { } preview)
                return Result<CreatedBooking>.Fail(priced.Error!);
            var quote = preview.Quote;

            var date = quote.Interval.OperatingDate;
            var dateKey = date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            await LockAsync(db, [$"AeroZone:BookingCodeSequence:{dateKey}"], ct);
            var fresh = clock.Now;
            var time = BookingTimeRules.Validate(slot.Times.Start, slot.Times.End, channel, fresh, settings);
            if (!time.IsSuccess)
                return Result<CreatedBooking>.Fail(time.Error);
            if (selection?.LookupProof is not null &&
                await ReadCustomerAsync(db, actor, selection, channel, fresh, ct) is null)
                return Result<CreatedBooking>.Fail(Forbidden);

            var sequence = await db.BookingCodeSequences.FindAsync([date], ct);
            if (sequence is null)
            {
                sequence = new BookingCodeSequence { BookingDate = date };
                db.BookingCodeSequences.Add(sequence);
            }
            if (sequence.LastSequence >= MaximumSequence)
                return Result<CreatedBooking>.Fail(new Error("BKG_INVALID_STATE", "Đã hết mã đặt sân cho ngày chơi này."));
            sequence.LastSequence++;
            await db.SaveChangesAsync(ct);

            var createdAt = LocalSecond(fresh);
            var booking = BuildBooking(slot, customer.Id, actor.Id, channel, snapshot, settings, quote,
                $"BK{dateKey}-{sequence.LastSequence.ToString("D3", CultureInfo.InvariantCulture)}", createdAt);
            db.Bookings.Add(booking);
            await db.SaveChangesAsync(ct);
            db.BookingPriceDetails.AddRange(quote.Blocks.Select(x => new BookingPriceDetail
            {
                BookingId = booking.Id, StartTime = x.Start, EndTime = x.End, PricePerHour = x.PricePerHour,
                Amount = x.Amount, Revision = 1, IsCurrent = true
            }));
            await db.SaveChangesAsync(ct);
            store.Record(db, actor, Action, booking.Id, correlationId, after: new
            {
                booking.BookingCode, booking.CourtId, BranchId = court.BranchId, booking.StartTime, booking.EndTime,
                Status = booking.Status.ToString(), Channel = channel.ToString(), booking.FinalAmount, booking.DepositAmount
            }, now: createdAt);
            await db.SaveChangesAsync(ct);

            // An ambiguous commit cannot be retried safely until a receipt exists.
            commitStarted = true;
            await transaction.CommitAsync(ct);
            return Result<CreatedBooking>.Ok(new(booking.Id, booking.BookingCode, booking.Status, channel,
                preview, booking.DepositDeadlineAt, booking.HoldExpiresAt));
        }
    }

    private static bool ValidSlot(BookingSlot? slot, CounterCustomerSelection? customer, BookingChannel channel) =>
        slot is { CourtId: > 0, Times: not null } && DateOnly.FromDateTime(slot.Times.Start) != DateOnly.MaxValue &&
        (channel == BookingChannel.Online || customer is { CustomerId: > 0 });

    private static Task LockConfigurationAsync(AppDbContext db, CancellationToken ct) =>
        LockAsync(db, [SystemConfigurationLocks.Tiers, SystemConfigurationLocks.Prices, SystemConfigurationLocks.Settings], ct, shared: true);

    private async Task<Customer?> ReadCustomerAsync(AppDbContext db, User actor, CounterCustomerSelection? selection,
        BookingChannel channel, DateTimeOffset now, CancellationToken ct)
    {
        if (channel == BookingChannel.Online)
            return await OwnedCustomer(db, actor.Id).SingleOrDefaultAsync(ct);

        var id = selection!.CustomerId;
        var scoped = await CustomerAdministration.Scoped(db, actor).AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.IsActive && !x.IsWalkIn, ct);
        if (scoped is not null ||
            selectionProofs.AuthorizedPhone(current.SessionBinding, selection.LookupProof, actor, id, now) is not { } phone)
            return scoped;
        return await db.Customers.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == id && x.IsActive && !x.IsWalkIn && x.PhoneNumber == phone, ct);
    }

    private static Result<BookingContact> ValidateContact(BookingContact? input, BookingChannel channel)
    {
        var name = input?.Name?.Trim();
        var rawPhone = input?.Phone?.Trim();
        var notes = input?.Notes?.Trim();
        if (string.IsNullOrEmpty(name) || channel == BookingChannel.Online && string.IsNullOrEmpty(rawPhone))
            return Result<BookingContact>.Fail(new Error("BKG_CONTACT_REQUIRED", "Nhập thông tin liên hệ bắt buộc.",
                string.IsNullOrEmpty(name) ? nameof(BookingContact.Name) : nameof(BookingContact.Phone)));
        if (!ManagementStore.ValidText(name, 100) || notes is { Length: > 500 })
            return Result<BookingContact>.Fail(Invalid);
        var phone = LoginIdentifier.Parse(rawPhone).Phone;
        if (!string.IsNullOrEmpty(rawPhone) && phone is null)
            return Result<BookingContact>.Fail(new Error("VAL_FORMAT", "Số điện thoại liên hệ không hợp lệ.", nameof(BookingContact.Phone)));
        return Result<BookingContact>.Ok(new(name, phone, string.IsNullOrEmpty(notes) ? null : notes));
    }

    private static async Task<Result<BookingPreview>> QuoteAsync(AppDbContext db, BookingSlot slot, BookingCourt court,
        Customer customer, SettingsSnapshot settings, DateTimeOffset now, BookingChannel channel, CancellationToken ct)
    {
        var checkedTime = BookingTimeRules.Validate(slot.Times.Start, slot.Times.End, channel, now, settings);
        if (checkedTime.Data is not { } time)
            return Result<BookingPreview>.Fail(checkedTime.Error!);
        var existing = await OccupancyAsync(db, time.OperatingDate, [court.Id], ct);
        var occupancy = BookingOccupancyRules.Validate(court.Id, time, existing);
        if (!occupancy.IsSuccess)
            return Result<BookingPreview>.Fail(occupancy.Error);
        var discount = await db.MembershipTiers.AsNoTracking().Where(x => x.Id == customer.MembershipTierId)
            .Select(x => (decimal?)x.DiscountPercent).SingleOrDefaultAsync(ct);
        if (discount is null)
            return Result<BookingPreview>.Fail(InvalidSettings);
        var prices = await db.PriceRules.AsNoTracking().Where(x => x.IsActive)
            .Select(x => new PriceBand(x.DayType, x.StartMinute, x.EndMinute, x.PricePerHour)).ToArrayAsync(ct);
        var quote = PricingCalculator.Calculate(time, prices, new(BookingType.Single, false, discount.Value, settings.DepositPercent));
        return quote.Data is { } priced
            ? Result<BookingPreview>.Ok(new(court, priced)) : Result<BookingPreview>.Fail(quote.Error!);
    }

    private static Booking BuildBooking(BookingSlot slot, int customer, int actor, BookingChannel channel,
        BookingContact contact, SettingsSnapshot settings, BookingPriceQuote quote, string code, DateTime now)
    {
        var pending = quote.DepositAmount > 0;
        var depositWindow = TimeSpan.FromHours(settings.DepositDeadlineHours);
        DateTime? deadline = pending && channel == BookingChannel.Online
            ? slot.Times.Start - now <= depositWindow ? slot.Times.Start : now.Add(depositWindow)
            : null;
        return new Booking
        {
            BookingCode = code, CourtId = slot.CourtId, CustomerId = customer, CreatedByUserId = actor, CreatedAt = now,
            StartTime = quote.Interval.Start, EndTime = quote.Interval.End, Channel = channel, BookingType = BookingType.Single,
            Status = pending ? BookingStatus.Pending : BookingStatus.Confirmed,
            ContactName = contact.Name!, ContactPhone = contact.Phone, Notes = contact.Notes,
            OriginalAmount = quote.OriginalAmount, DiscountPercent = quote.DiscountPercent, FinalAmount = quote.FinalAmount,
            DepositAmount = quote.DepositAmount, DepositPercentSnapshot = quote.DepositPercentSnapshot, PriceRevision = 1,
            DepositDeadlineHoursSnapshot = settings.DepositDeadlineHours, FreeCancelHoursSnapshot = settings.FreeCancelHours,
            NoShowGraceMinutesSnapshot = settings.NoShowGraceMinutes, BankTransferGraceMinutesSnapshot = settings.BankTransferGraceMinutes,
            DepositDeadlineAt = deadline, HoldExpiresAt = deadline
        };
    }
}

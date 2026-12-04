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
using Microsoft.Extensions.Logging;
using static AeroZone.Infrastructure.Bookings.BookingReceipts;
using static AeroZone.Infrastructure.Bookings.BookingReads;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Bookings;

internal sealed class SqlBookingService(ManagementStore store, ICurrentUser current, IClock clock,
    ExactPhoneSelectionProofs selectionProofs, ILogger<SqlBookingService>? logger = null) : IBookingService
{
    private const string Action = "Booking.Created";
    private const int MaximumSequence = 999_999_999;
    private static readonly Error Concurrency = new("BKG_CONCURRENCY", "Khung giờ vừa thay đổi. Vui lòng kiểm tra lại.");
    private static readonly Error WriteFailed = new("BKG_INVALID_STATE", "Chưa thể lưu đơn đặt sân.");
    private static readonly Error PendingLimit = new("BKG_PENDING_LIMIT", "Bạn đã đạt giới hạn đơn đặt trực tuyến đang chờ cọc.");

    public Task<Result<BookingPreview>> PreviewCounterAsync(BookingSlot slot, CounterCustomerSelection customer, CancellationToken ct) =>
        PreviewAsync(slot, customer, BookingChannel.Counter, ct);

    public Task<Result<BookingPreview>> PreviewOnlineAsync(BookingSlot slot, CancellationToken ct) =>
        PreviewAsync(slot, null, BookingChannel.Online, ct);

    public Task<Result<CreatedBooking>> CreateCounterAsync(BookingSlot slot, CounterCustomerSelection customer,
        BookingContact contact, string requestKey, Guid correlationId, CancellationToken ct) =>
        CreateAsync(slot, customer, contact, BookingChannel.Counter, requestKey, correlationId, ct);

    public Task<Result<CreatedBooking>> CreateOnlinePayAtCounterAsync(BookingSlot slot, BookingContact contact,
        string requestKey, Guid correlationId, CancellationToken ct) =>
        CreateAsync(slot, null, contact, BookingChannel.Online, requestKey, correlationId, ct);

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
            return Result<BookingPreview>.Fail(channel == BookingChannel.Counter
                ? await MissingCounterCourtAsync(db, actor, slot.CourtId, ct) : Unavailable);
        var customer = await ReadCustomerAsync(db, actor, selection, channel, now, ct);
        if (customer is null)
            return Result<BookingPreview>.Fail(Forbidden);
        var settings = await SettingsAsync(db, ct);
        return settings is null
            ? Result<BookingPreview>.Fail(InvalidSettings)
            : await QuoteAsync(db, slot, court, customer, settings, now, channel, ct);
    }

    private async Task<Result<CreatedBooking>> CreateAsync(BookingSlot slot, CounterCustomerSelection? selection,
        BookingContact contact, BookingChannel channel, string requestKey, Guid correlationId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var validated = !ValidSlot(slot, selection, channel) ? Result<BookingContact>.Fail(Invalid)
            : !BookingRequest.IsValidKey(requestKey) ? Result<BookingContact>.Fail(new Error("VAL_FORMAT",
                "Khóa yêu cầu phải gồm 1–64 chữ cái thường ASCII hoặc chữ số.", nameof(requestKey)))
            : BookingRequest.ValidateInterval(slot.Times) is { } invalidTime ? Result<BookingContact>.Fail(invalidTime)
            : ValidateContact(contact, channel);
        var result = validated.Data is { } snapshot ? await ExecuteAsync(snapshot) : Result<CreatedBooking>.Fail(validated.Error!);
        if (result.Error is { } failure && failure != OutcomeUnknown)
        {
            try
            {
                await using var auditDb = await store.OpenAsync(ct);
                var actor = current.Identity is { } identity
                    ? await auditDb.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == identity.Id, ct) : null;
                store.Record(auditDb, actor, Action, null, correlationId, after: new { Reason = failure.Code },
                    outcome: failure == Forbidden ? AuditOutcome.Denied : AuditOutcome.Failed, now: LocalSecond(clock.Now));
                await auditDb.SaveChangesAsync(ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
            {
                logger?.LogWarning("Could not record the final denial or failure of a booking request.");
            }
        }
        return result;

        async Task<Result<CreatedBooking>> ExecuteAsync(BookingContact snapshot)
        {
            string? expectedHash = null;
            for (var retry = 0; ; retry++)
            {
                var commitStarted = false;
                try
                {
                    return await AttemptAsync(snapshot, () => commitStarted = true);
                }
                catch (Exception error) when (!ct.IsCancellationRequested && commitStarted && BookingSqlFailures.IsUncertainCommit(error))
                {
                    logger?.LogWarning("Booking commit acknowledgement was not confirmed. Looking for the durable receipt.");
                    return await RecoverAsync(snapshot);
                }
                catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsReceiptDuplicate(error))
                {
                    return await RecoverAsync(snapshot);
                }
                catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
                {
                    if (!BookingSqlFailures.IsTransient(error))
                        return Result<CreatedBooking>.Fail(WriteFailed);
                    if (retry == BookingSqlFailures.MaximumRetries)
                        return Result<CreatedBooking>.Fail(Concurrency);
                    logger?.LogWarning("Retrying booking creation after a rolled-back SQL attempt.");
                    await Task.Delay(BookingSqlFailures.Backoff(retry), ct);
                }
            }

            async Task<Result<CreatedBooking>> AttemptAsync(BookingContact data, Action markCommit)
            {
                // Candidate IDs are read without a Serializable row lock before the ordered application locks.
                var identity = current.Identity;
                if (!AllowedChannel(identity, channel))
                    return Result<CreatedBooking>.Fail(Forbidden);
                await using var db = await store.OpenAsync(ct);
                var limitedToBranch = identity!.Role is Role.Manager or Role.Staff;
                var branchId = await db.Courts.AsNoTracking().Where(x => x.Id == slot.CourtId &&
                        (!limitedToBranch || x.BranchId == identity.BranchId))
                    .Select(x => (int?)x.BranchId).SingleOrDefaultAsync(ct);
                var customerId = await CandidateCustomerAsync(db, identity.Id, selection, channel, ct);
                if (customerId is null)
                    return Result<CreatedBooking>.Fail(Forbidden);
                var hash = BookingRequest.Hash(slot, customerId.Value, channel, data);
                expectedHash ??= hash;
                if (!string.Equals(expectedHash, hash, StringComparison.Ordinal))
                    return Result<CreatedBooking>.Fail(Forbidden);
                var scope = ReceiptScope.Create(identity.Id, requestKey, hash);
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                await LockConfigurationAsync(db, ct);
                await LockAsync(db, [scope.Resource], ct);
                await LockAsync(db, [ManagementStore.Resource("User", identity.Id)], ct);
                var actor = await ActorAsync(store, db, channel, LocalSecond(clock.Now), ct);
                if (actor is null || actor.Id != identity.Id)
                    return Result<CreatedBooking>.Fail(Forbidden);
                if (await FindAsync(db, actor, scope, ct) is { } existing)
                    return existing;
                if (branchId is null)
                    return Result<CreatedBooking>.Fail(channel == BookingChannel.Counter
                        ? await MissingCounterCourtAsync(db, actor, slot.CourtId, ct) : Unavailable);
                var created = await CreateInTransactionAsync(db, actor, scope, branchId.Value, customerId.Value, data);
                if (created.IsSuccess)
                {
                    markCommit();
                    await transaction.CommitAsync(ct);
                }
                return created;
            }

            async Task<Result<CreatedBooking>> RecoverAsync(BookingContact data)
            {
                for (var retry = 0; ; retry++)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var identity = current.Identity;
                        if (!AllowedChannel(identity, channel))
                            return Result<CreatedBooking>.Fail(Forbidden);
                        await using var db = await store.OpenAsync(ct);
                        var customerId = await CandidateCustomerAsync(db, identity!.Id, selection, channel, ct);
                        if (customerId is null)
                            return Result<CreatedBooking>.Fail(Forbidden);
                        var hash = BookingRequest.Hash(slot, customerId.Value, channel, data);
                        if (!string.Equals(expectedHash, hash, StringComparison.Ordinal))
                            return Result<CreatedBooking>.Fail(Forbidden);
                        var scope = ReceiptScope.Create(identity.Id, requestKey, hash);
                        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                        await LockAsync(db, [scope.Resource], ct);
                        await LockAsync(db, [ManagementStore.Resource("User", identity.Id)], ct);
                        var actor = await ActorAsync(store, db, channel, LocalSecond(clock.Now), ct);
                        if (actor is null || actor.Id != identity.Id)
                            return Result<CreatedBooking>.Fail(Forbidden);
                        return await FindAsync(db, actor, scope, ct) ?? Result<CreatedBooking>.Fail(OutcomeUnknown);
                    }
                    catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
                    {
                        if (!BookingSqlFailures.IsTransient(error) || retry == BookingSqlFailures.MaximumRecoveryRetries)
                            return Result<CreatedBooking>.Fail(OutcomeUnknown);
                        await Task.Delay(BookingSqlFailures.Backoff(retry), ct);
                    }
                }
            }
        }

        async Task<Result<CreatedBooking>> CreateInTransactionAsync(AppDbContext db, User actor, ReceiptScope scope,
            int branchId, int customerId, BookingContact snapshot)
        {
            await LockAsync(db, [ManagementStore.Resource("Branch", branchId)], ct, shared: true);
            await LockAsync(db, [ManagementStore.Resource("Customer", customerId)], ct);
            await LockAsync(db, [ManagementStore.Resource("Court", slot.CourtId)], ct);

            if (channel == BookingChannel.Counter && !ManagementStore.InBranch(actor, branchId))
                return Result<CreatedBooking>.Fail(Forbidden);
            var court = await Courts(db, actor, branchId, slot.CourtId).SingleOrDefaultAsync(ct);
            if (court is null)
                return Result<CreatedBooking>.Fail(Unavailable);
            var customer = await ReadCustomerAsync(db, actor, selection, channel, clock.Now, ct);
            if (customer is null || customer.Id != customerId)
                return Result<CreatedBooking>.Fail(Forbidden);
            var settings = await SettingsAsync(db, ct);
            if (settings is null)
                return Result<CreatedBooking>.Fail(InvalidSettings);
            var priced = await QuoteAsync(db, slot, court, customer, settings, clock.Now, channel, ct, courtWriteLockHeld: true);
            if (priced.Data is not { } preview)
                return Result<CreatedBooking>.Fail(priced.Error!);
            var quote = preview.Quote;
            if (channel == BookingChannel.Online && quote.DepositAmount > 0 &&
                await db.Bookings.CountAsync(b => b.CustomerId == customerId && b.Channel == BookingChannel.Online &&
                    b.Status == BookingStatus.Pending, ct) >= settings.MaxPendingPerCustomer)
                return Result<CreatedBooking>.Fail(PendingLimit);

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

            // The per-date application lock covers a missing sequence as well as an existing row.
            // A Serializable gap read would lock the same missing-key interval for unrelated dates.
            var sequence = await db.BookingCodeSequences.FromSqlInterpolated($"""
                SELECT * FROM dbo.BookingCodeSequences WITH (READCOMMITTEDLOCK)
                WHERE BookingDate = {date}
                """).SingleOrDefaultAsync(ct);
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
            var audit = store.Record(db, actor, Action, booking.Id, correlationId, after: new
            {
                booking.BookingCode, booking.CourtId, BranchId = court.BranchId, booking.StartTime, booking.EndTime,
                Status = booking.Status.ToString(), Channel = channel.ToString(), booking.FinalAmount, booking.DepositAmount
            }, now: createdAt);
            scope.Attach(audit, booking.Id);
            await db.SaveChangesAsync(ct);

            return Result<CreatedBooking>.Ok(Snapshot(booking, court, quote.Blocks.Select(block =>
                new BookingBlockSnapshot(block.Start, block.End, block.PricePerHour, block.Amount)), isReplay: false));
        }
    }

    private static bool AllowedChannel(CurrentUserIdentity? user, BookingChannel channel) => channel == BookingChannel.Online
        ? user is { Role: Role.Customer } : user is { Role: Role.Admin or Role.Manager or Role.Staff };

    private static Task<int?> CandidateCustomerAsync(AppDbContext db, int actorId, CounterCustomerSelection? selection,
        BookingChannel channel, CancellationToken ct) => channel == BookingChannel.Online
        ? OwnedCustomer(db, actorId).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct)
        : Task.FromResult<int?>(selection!.CustomerId);

    private static bool ValidSlot(BookingSlot? slot, CounterCustomerSelection? customer, BookingChannel channel) =>
        slot is { CourtId: > 0, Times: not null } && DateOnly.FromDateTime(slot.Times.Start) != DateOnly.MaxValue &&
        (channel == BookingChannel.Online || customer is { CustomerId: > 0 });

    // Keep the same ordinal acquisition order, timeout and transaction ownership as LockAsync.
    private static Task LockConfigurationAsync(AppDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = {SystemConfigurationLocks.Tiers},
                @LockMode = 'Shared', @LockOwner = 'Transaction', @LockTimeout = 3000;
            IF @result < 0 THROW 51020, 'Authentication lock unavailable.', 1;
            EXEC @result = sys.sp_getapplock @Resource = {SystemConfigurationLocks.Prices},
                @LockMode = 'Shared', @LockOwner = 'Transaction', @LockTimeout = 3000;
            IF @result < 0 THROW 51020, 'Authentication lock unavailable.', 1;
            EXEC @result = sys.sp_getapplock @Resource = {SystemConfigurationLocks.Settings},
                @LockMode = 'Shared', @LockOwner = 'Transaction', @LockTimeout = 3000;
            IF @result < 0 THROW 51020, 'Authentication lock unavailable.', 1;
            """, ct);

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
        if (!ManagementStore.ValidText(name, 100) || notes is { Length: > 500 } ||
            !BookingRequest.IsValidText(name) || !BookingRequest.IsValidText(notes))
            return Result<BookingContact>.Fail(Invalid);
        var phone = LoginIdentifier.Parse(rawPhone).Phone;
        if (!string.IsNullOrEmpty(rawPhone) && phone is null)
            return Result<BookingContact>.Fail(new Error("VAL_FORMAT", "Số điện thoại liên hệ không hợp lệ.", nameof(BookingContact.Phone)));
        return Result<BookingContact>.Ok(new(name, phone, string.IsNullOrEmpty(notes) ? null : notes));
    }

    private static async Task<Result<BookingPreview>> QuoteAsync(AppDbContext db, BookingSlot slot, BookingCourt court,
        Customer customer, SettingsSnapshot settings, DateTimeOffset now, BookingChannel channel, CancellationToken ct,
        bool courtWriteLockHeld = false)
    {
        var checkedTime = BookingTimeRules.Validate(slot.Times.Start, slot.Times.End, channel, now, settings);
        if (checkedTime.Data is not { } time)
            return Result<BookingPreview>.Fail(checkedTime.Error!);
        var existing = await OccupancyAsync(db, time.OperatingDate, [court.Id], ct, courtWriteLockHeld);
        var occupancy = BookingOccupancyRules.Validate(court.Id, time, existing);
        if (!occupancy.IsSuccess)
            return Result<BookingPreview>.Fail(occupancy.Error);
        var configuration = await db.MembershipTiers.AsNoTracking().Where(x => x.Id == customer.MembershipTierId)
            .Select(x => new
            {
                x.DiscountPercent,
                Prices = db.PriceRules.AsNoTracking().Where(price => price.IsActive)
                    .OrderBy(price => price.Id)
                    .Select(price => new PriceBand(price.DayType, price.StartMinute, price.EndMinute, price.PricePerHour)).ToArray()
            }).SingleOrDefaultAsync(ct);
        if (configuration is null)
            return Result<BookingPreview>.Fail(InvalidSettings);
        var quote = PricingCalculator.Calculate(time, configuration.Prices,
            new(BookingType.Single, false, configuration.DiscountPercent, settings.DepositPercent));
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

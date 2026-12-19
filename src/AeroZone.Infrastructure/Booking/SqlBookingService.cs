using System.Data;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using static AeroZone.Infrastructure.Bookings.BookingReceipts;
using static AeroZone.Infrastructure.Bookings.BookingReads;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Bookings;

internal sealed partial class SqlBookingService(ManagementStore store, ICurrentUser current, IClock clock,
    ExactPhoneSelectionProofs selectionProofs, ILogger<SqlBookingService>? logger = null, BookingNotifications? notifications = null,
    SqlVerificationService? verification = null, FakeOnlineBankAccounts? bankAccounts = null,
    Func<string>? payRefGenerator = null)
    : IBookingService, IWalkInService
{
    private const string Action = "Booking.Created";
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
        BookingChannel channel, CancellationToken ct, bool walkIn = false)
    {
        if (!ValidSlot(slot, selection, channel, walkIn))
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
        var online = channel == BookingChannel.Online
            ? await store.ReadOnlineOwnerAsync(db, LocalSecond(now), ct, slot.CourtId, includeSettings: true) : null;
        var counter = channel == BookingChannel.Counter
            ? await store.ReadCounterPreviewAsync(db, slot.CourtId, LocalSecond(now), ct) : null;
        var actor = online?.Actor ?? counter?.Actor;
        if (actor is null)
            return Result<BookingPreview>.Fail(Forbidden);
        var court = online?.Court ?? counter?.Court;
        if (court is null)
            return Result<BookingPreview>.Fail(channel == BookingChannel.Counter
                ? await MissingCounterCourtAsync(db, actor, slot.CourtId, ct) : Unavailable);
        var customer = online?.Customer ?? await ReadCustomerAsync(db, actor, selection, channel, now, ct, walkIn);
        if (customer is null)
            return Result<BookingPreview>.Fail(Forbidden);
        var settings = online?.Settings ?? counter?.Settings;
        return settings is null
            ? Result<BookingPreview>.Fail(InvalidSettings)
            : await QuoteAsync(db, slot, court, customer, settings, now, channel, ct, walkIn: walkIn);
    }

    private async Task<Result<CreatedBooking>> CreateAsync(BookingSlot slot, CounterCustomerSelection? selection,
        BookingContact contact, BookingChannel channel, string requestKey, Guid correlationId, CancellationToken ct, bool walkIn = false,
        OnlineBookingConfirmation? confirmation = null)
    {
        ct.ThrowIfCancellationRequested();
        var bankSelected = confirmation?.PaymentMethod == OnlinePaymentMethod.BankTransfer;
        var validated = !ValidSlot(slot, selection, channel, walkIn) ? Result<BookingContact>.Fail(Invalid)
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

        ReceiptScope Scope(int actorId, int customerId, BookingContact data) => confirmation is not null
            ? OnlineReceipt(actorId, requestKey, confirmation.DraftId, data, confirmation.UpdatePhone, confirmation.PaymentMethod)
            : walkIn ? ReceiptScope.Create(actorId, requestKey, HashPayload(new
            {
                slot.CourtId, ConfirmedStart = slot.Times.Start.Ticks, End = slot.Times.End.Ticks,
                CustomerId = selection?.CustomerId, data.Name, data.Phone, data.Notes
            }), "CreateWalkInBooking")
            : ReceiptScope.Create(actorId, requestKey, BookingRequest.Hash(slot, customerId, channel, data));

        async Task<Result<CreatedBooking>> ExecuteAsync(BookingContact snapshot)
        {
            string? expectedHash = null;
            string? issuedPhoneStamp = null;
            for (var retry = 0; ; retry++)
            {
                var commitStarted = false;
                try
                {
                    var written = await AttemptAsync(snapshot, () => commitStarted = true);
                    if (commitStarted && written.Data is { } created)
                        await PublishAsync(created);
                    return written;
                }
                catch (Exception error) when (commitStarted &&
                    (BookingSqlFailures.IsUncertainCommit(error) || error is OperationCanceledException))
                {
                    if (ct.IsCancellationRequested && notifications is null)
                        ct.ThrowIfCancellationRequested();
                    logger?.LogWarning("Booking commit acknowledgement was not confirmed. Looking for the durable receipt.");
                    using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    var recovered = await RecoverAsync(snapshot, ct.IsCancellationRequested ? recovery.Token : ct);
                    if (recovered.Data is { } created)
                        await PublishAsync(created);
                    ct.ThrowIfCancellationRequested();
                    return recovered;
                }
                catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsReceiptDuplicate(error))
                {
                    return await RecoverAsync(snapshot, ct);
                }
                catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
                {
                    if (!BookingSqlFailures.IsTransient(error) && !(bankSelected && BookingSqlFailures.IsPayRefDuplicate(error)))
                        return Result<CreatedBooking>.Fail(WriteFailed);
                    if (retry == BookingSqlFailures.MaximumRetries)
                        return Result<CreatedBooking>.Fail(Concurrency);
                    logger?.LogWarning("Retrying booking creation after a rolled-back SQL attempt.");
                    await Task.Delay(BookingSqlFailures.Backoff(retry), ct);
                }
            }

            Task PublishAsync(CreatedBooking created) => notifications?.PublishAsync(
                [new(created.Snapshot.Court.BranchId, DateOnly.FromDateTime(created.Snapshot.Quote.Times.Start))]) ?? Task.CompletedTask;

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
                var customerId = await CandidateCustomerAsync(db, identity.Id, selection, channel, ct, walkIn);
                if (customerId is null)
                    return Result<CreatedBooking>.Fail(Forbidden);
                var scope = Scope(identity.Id, customerId.Value, data);
                var hash = scope.Hash;
                expectedHash ??= hash;
                if (!string.Equals(expectedHash, hash, StringComparison.Ordinal))
                    return Result<CreatedBooking>.Fail(Forbidden);
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                await LockConfigurationAsync(db, ct, bankSelected);
                await LockAsync(db, [scope.Resource], ct);
                var phoneProof = BoundPhoneProof(confirmation, identity.Id, customerId.Value, data.Phone);
                if (phoneProof is not null)
                    await LockAsync(db, SqlVerificationService.Keys(phoneProof.Scope)
                        .Concat(IdentityKeys(LoginIdentifier.Parse(data.Phone!))), ct);
                await LockAsync(db, [ManagementStore.Resource("User", identity.Id)], ct);
                var actor = await ActorAsync(store, db, channel, LocalSecond(clock.Now), ct);
                if (actor is null || actor.Id != identity.Id)
                    return Result<CreatedBooking>.Fail(Forbidden);
                if (await FindAsync(db, actor, scope, ct) is { } existing)
                    return existing;
                if (branchId is null)
                    return Result<CreatedBooking>.Fail(channel == BookingChannel.Counter
                        ? await MissingCounterCourtAsync(db, actor, slot.CourtId, ct) : Unavailable);
                var created = await CreateInTransactionAsync(db, transaction, actor, scope, branchId.Value, customerId.Value, data, phoneProof);
                if (created.IsSuccess)
                {
                    if (created.Data!.PhoneChanged) issuedPhoneStamp = actor.SecurityStamp;
                    markCommit();
                    await transaction.CommitAsync(ct);
                }
                return created;
            }

            async Task<Result<CreatedBooking>> RecoverAsync(BookingContact data, CancellationToken recoveryToken)
            {
                for (var retry = 0; ; retry++)
                {
                    recoveryToken.ThrowIfCancellationRequested();
                    try
                    {
                        var identity = current.Identity;
                        if (!AllowedChannel(identity, channel))
                            return Result<CreatedBooking>.Fail(Forbidden);
                        await using var db = await store.OpenAsync(recoveryToken);
                        var customerId = await CandidateCustomerAsync(db, identity!.Id, selection, channel, recoveryToken, walkIn);
                        if (customerId is null)
                            return Result<CreatedBooking>.Fail(Forbidden);
                        var scope = Scope(identity.Id, customerId.Value, data);
                        var hash = scope.Hash;
                        if (!string.Equals(expectedHash, hash, StringComparison.Ordinal))
                            return Result<CreatedBooking>.Fail(Forbidden);
                        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, recoveryToken);
                        await LockAsync(db, [scope.Resource], recoveryToken);
                        await LockAsync(db, [ManagementStore.Resource("User", identity.Id)], recoveryToken);
                        var actor = await ActorAsync(store, db, channel, LocalSecond(clock.Now), recoveryToken);
                        if (actor is null && issuedPhoneStamp is { } committedStamp)
                        {
                            // Only the initiating request knows the stamp generated by its own write.
                            var now = LocalSecond(clock.Now);
                            actor = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == identity.Id &&
                                x.Username == identity.Username && x.Role == Role.Customer && x.IsActive && !x.MustChangePassword &&
                                x.SecurityStamp == committedStamp && (x.LockoutEnd == null || x.LockoutEnd <= now), recoveryToken);
                        }
                        if (actor is null || actor.Id != identity.Id)
                            return Result<CreatedBooking>.Fail(confirmation is not null && confirmation.UpdatePhone ? OutcomeUnknown : Forbidden);
                        var receipt = await FindAsync(db, actor, scope, recoveryToken);
                        return receipt?.Data is { } recovered && issuedPhoneStamp == actor.SecurityStamp
                            ? Result<CreatedBooking>.Ok(recovered with { PhoneChanged = true })
                            : receipt ?? Result<CreatedBooking>.Fail(OutcomeUnknown);
                    }
                    catch (Exception error) when (!recoveryToken.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
                    {
                        if (!BookingSqlFailures.IsTransient(error) || retry == BookingSqlFailures.MaximumRecoveryRetries)
                            return Result<CreatedBooking>.Fail(OutcomeUnknown);
                        await Task.Delay(BookingSqlFailures.Backoff(retry), recoveryToken);
                    }
                }
            }
        }

        async Task<Result<CreatedBooking>> CreateInTransactionAsync(AppDbContext db,
            Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction, User actor, ReceiptScope scope,
            int branchId, int customerId, BookingContact snapshot, BookingPhoneProof? phoneProof)
        {
            if (confirmation is not null && confirmation.DraftExpiresAt <= clock.Now)
                return Result<CreatedBooking>.Fail(ConfirmationMissing);
            await LockAsync(db, [ManagementStore.Resource("Branch", branchId)], ct, shared: true);
            await LockAsync(db, [ManagementStore.Resource("Customer", customerId)], ct);
            await LockAsync(db, [ManagementStore.Resource("Court", slot.CourtId)], ct);

            if (channel == BookingChannel.Counter && !ManagementStore.InBranch(actor, branchId))
                return Result<CreatedBooking>.Fail(Forbidden);
            var court = await Courts(db, actor, branchId, slot.CourtId).SingleOrDefaultAsync(ct);
            if (court is null)
                return Result<CreatedBooking>.Fail(Unavailable);
            var customer = await ReadCustomerAsync(db, actor, selection, channel, clock.Now, ct, walkIn);
            if (customer is null || customer.Id != customerId)
                return Result<CreatedBooking>.Fail(Forbidden);
            VerificationChallenge? challenge = null;
            if (confirmation?.UpdatePhone == true && (customer.PhoneNumber != snapshot.Phone || customer.PhoneVerifiedAt is null))
            {
                if (phoneProof is null || phoneProof.ExpiresAt <= clock.Now || verification is null)
                    return Result<CreatedBooking>.Fail(PhoneProofRequired);
                var (item, wrong) = await verification.CheckCodeAsync(db, phoneProof.Scope, confirmation.Code ?? "",
                    actor, LocalSecond(clock.Now), ct);
                if (item is null)
                {
                    if (wrong)
                    {
                        await db.SaveChangesAsync(ct);
                        await transaction.CommitAsync(ct);
                    }
                    return Result<CreatedBooking>.Fail(SqlVerificationService.Invalid);
                }
                if (await SqlAccountLifecycle.ContactTakenAsync(db, LoginIdentifier.Parse(snapshot.Phone!), customer.Id, ct))
                    return Result<CreatedBooking>.Fail(PhoneUnavailable);
                challenge = item;
            }
            var settings = await SettingsAsync(db, ct);
            if (settings is null)
                return Result<CreatedBooking>.Fail(InvalidSettings);
            var priced = await QuoteAsync(db, slot, court, customer, settings, clock.Now, channel, ct, courtWriteLockHeld: true, walkIn: walkIn);
            if (priced.Data is not { } preview)
                return Result<CreatedBooking>.Fail(priced.Error!);
            var quote = preview.Quote;
            OnlineBankRecipient? recipient = null;
            if (confirmation is not null)
            {
                var terms = OnlineBookingTerms.From(quote, settings);
                if (bankSelected)
                {
                    recipient = await ReadRecipientAsync(db, branchId, ct);
                    if (recipient is null)
                        return Result<CreatedBooking>.Fail(BankUnavailable);
                }
                var fingerprint = recipient is null
                    ? BookingRequest.Fingerprint(terms)
                    : BankTerms(terms, recipient, settings.BankTransferGraceMinutes);
                if (!string.Equals(fingerprint, confirmation.Terms, StringComparison.Ordinal))
                    return Result<CreatedBooking>.Fail(new("BKG_STALE", "Giá, chính sách hoặc tài khoản nhận đã thay đổi. Vui lòng xác nhận lại."));
            }
            if (channel == BookingChannel.Online && quote.DepositAmount > 0 &&
                await db.Bookings.CountAsync(b => b.CustomerId == customerId && b.Channel == BookingChannel.Online &&
                    b.Status == BookingStatus.Pending, ct) >= settings.MaxPendingPerCustomer)
                return Result<CreatedBooking>.Fail(PendingLimit);

            var date = quote.Interval.OperatingDate;
            await LockAsync(db, [SequenceResource(date)], ct);
            var fresh = clock.Now;
            if (confirmation is not null && confirmation.DraftExpiresAt <= fresh)
                return Result<CreatedBooking>.Fail(ConfirmationMissing);
            if (challenge is not null && (phoneProof!.ExpiresAt <= fresh || challenge.ExpiresAt <= LocalSecond(fresh)))
                return Result<CreatedBooking>.Fail(SqlVerificationService.Invalid);
            var time = ValidateTime(slot, channel, fresh, settings, walkIn);
            if (!time.IsSuccess)
                return Result<CreatedBooking>.Fail(time.Error);
            if (selection?.LookupProof is not null &&
                await ReadCustomerAsync(db, actor, selection, channel, fresh, ct) is null)
                return Result<CreatedBooking>.Fail(Forbidden);

            var code = await AllocateCodeAsync(db, date, ct);
            if (code.Data is not { } codeValue)
                return Result<CreatedBooking>.Fail(code.Error!);

            var createdAt = LocalSecond(fresh);
            var booking = BuildBooking(slot, customer.Id, actor.Id, channel, snapshot, settings, quote,
                codeValue, createdAt, walkIn ? BookingType.WalkIn : BookingType.Single);
            if (recipient is not null && booking.DepositDeadlineAt is { } deadline)
            {
                booking.PayRef = payRefGenerator?.Invoke() ?? PayReference.Create();
                booking.BankBinSnapshot = recipient.Bin;
                booking.BankAccountNumberSnapshot = recipient.AccountNumber;
                booking.BankAccountNameSnapshot = recipient.AccountName;
                booking.BankNameSnapshot = recipient.BankName;
                var grace = TimeSpan.FromMinutes(booking.BankTransferGraceMinutesSnapshot);
                booking.HoldExpiresAt = booking.StartTime - deadline <= grace ? booking.StartTime : deadline.Add(grace);
            }
            await InsertBookingAsync(db, booking, quote, ct);
            if (challenge is not null)
                ApplyPhoneUpdate(db, actor, customer, challenge, snapshot.Phone!, createdAt, correlationId);
            var audit = store.Record(db, actor, Action, booking.Id, correlationId, after: new
            {
                booking.BookingCode, booking.CourtId, BranchId = court.BranchId, booking.StartTime, booking.EndTime,
                Status = booking.Status.ToString(), Channel = channel.ToString(), booking.FinalAmount, booking.DepositAmount
            }, now: createdAt);
            scope.Attach(audit, booking.Id);
            await db.SaveChangesAsync(ct);

            return Result<CreatedBooking>.Ok(Snapshot(booking, court, quote.Blocks.Select(block =>
                new BookingBlockSnapshot(block.Start, block.End, block.PricePerHour, block.Amount)), isReplay: false)
                with { PhoneChanged = challenge is not null });
        }
    }

    private static bool AllowedChannel(CurrentUserIdentity? user, BookingChannel channel) => channel == BookingChannel.Online
        ? user is { Role: Role.Customer } : user is { Role: Role.Admin or Role.Manager or Role.Staff };

    private static Task<int?> CandidateCustomerAsync(AppDbContext db, int actorId, CounterCustomerSelection? selection,
        BookingChannel channel, CancellationToken ct, bool walkIn) => channel == BookingChannel.Online
        ? OwnedCustomer(db, actorId).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct)
        : walkIn && selection is null
            ? db.Customers.AsNoTracking().Where(x => x.IsWalkIn).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct)
            : Task.FromResult<int?>(selection!.CustomerId);

    private static bool ValidSlot(BookingSlot? slot, CounterCustomerSelection? customer, BookingChannel channel, bool walkIn) =>
        slot is { CourtId: > 0, Times: not null } && DateOnly.FromDateTime(slot.Times.Start) != DateOnly.MaxValue &&
        (channel == BookingChannel.Online || customer is { CustomerId: > 0 } || walkIn && customer is null);

    // Keep the same ordinal acquisition order, timeout and transaction ownership as LockAsync.
    internal static Task LockConfigurationAsync(AppDbContext db, CancellationToken ct, bool receivingAccounts = false) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = {SystemConfigurationLocks.Tiers},
                @LockMode = 'Shared', @LockOwner = 'Transaction', @LockTimeout = 3000;
            IF @result < 0 THROW 51020, 'Authentication lock unavailable.', 1;
            EXEC @result = sys.sp_getapplock @Resource = {SystemConfigurationLocks.Prices},
                @LockMode = 'Shared', @LockOwner = 'Transaction', @LockTimeout = 3000;
            IF @result < 0 THROW 51020, 'Authentication lock unavailable.', 1;
            IF {receivingAccounts} = 1
            BEGIN
                EXEC @result = sys.sp_getapplock @Resource = {BranchManagement.ReceivingAccounts},
                    @LockMode = 'Shared', @LockOwner = 'Transaction', @LockTimeout = 3000;
                IF @result < 0 THROW 51020, 'Receiving account lock unavailable.', 1;
            END;
            EXEC @result = sys.sp_getapplock @Resource = {SystemConfigurationLocks.Settings},
                @LockMode = 'Shared', @LockOwner = 'Transaction', @LockTimeout = 3000;
            IF @result < 0 THROW 51020, 'Authentication lock unavailable.', 1;
            """, ct);

    internal async Task<Customer?> ReadCustomerAsync(AppDbContext db, User actor, CounterCustomerSelection? selection,
        BookingChannel channel, DateTimeOffset now, CancellationToken ct, bool walkIn = false)
    {
        if (channel == BookingChannel.Online)
            return await OwnedCustomer(db, actor.Id).SingleOrDefaultAsync(ct);

        if (walkIn && selection is null)
            return await ReadWalkInSingletonAsync(db, ct);
        var id = selection!.CustomerId;
        var scoped = await CustomerAdministration.Scoped(db, actor).AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id && x.IsActive && !x.IsWalkIn, ct);
        if (scoped is not null ||
            selectionProofs.AuthorizedPhone(current.SessionBinding, selection.LookupProof, actor, id, now) is not { } phone)
            return scoped;
        return await db.Customers.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == id && x.IsActive && !x.IsWalkIn && x.PhoneNumber == phone, ct);
    }

    internal static Result<BookingContact> ValidateContact(BookingContact? input, BookingChannel channel)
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

    internal static async Task<Result<BookingPreview>> QuoteAsync(AppDbContext db, BookingSlot slot, BookingCourt court,
        Customer customer, SettingsSnapshot settings, DateTimeOffset now, BookingChannel channel, CancellationToken ct,
        bool courtWriteLockHeld = false, bool walkIn = false)
    {
        var checkedTime = ValidateTime(slot, channel, now, settings, walkIn);
        if (checkedTime.Data is not { } time)
            return Result<BookingPreview>.Fail(checkedTime.Error!);
        var tier = db.MembershipTiers.AsNoTracking().Where(x => x.Id == customer.MembershipTierId);

        if (courtWriteLockHeld)
        {
            var existing = await OccupancyAsync(db, time.OperatingDate, [court.Id], ct, courtWriteLockHeld: true);
            var occupancy = BookingOccupancyRules.Validate(court.Id, time, existing);
            if (!occupancy.IsSuccess) return Result<BookingPreview>.Fail(occupancy.Error);
            var configuration = await tier.Select(x => new
            {
                x.DiscountPercent,
                Prices = db.PriceRules.AsNoTracking().Where(price => price.IsActive)
                    .OrderBy(price => price.Id)
                    .Select(price => new PriceBand(price.DayType, price.StartMinute, price.EndMinute, price.PricePerHour)).ToArray()
            }).SingleOrDefaultAsync(ct);
            return configuration is null ? Result<BookingPreview>.Fail(InvalidSettings)
                : Price(configuration.DiscountPercent, configuration.Prices);
        }

        var dayStart = time.OperatingDate.ToDateTime(TimeOnly.MinValue);
        var nextDay = dayStart.AddDays(1);
        var preview = await tier.Select(x => new
        {
            x.DiscountPercent,
            Prices = db.PriceRules.AsNoTracking().Where(price => price.IsActive)
                .OrderBy(price => price.Id)
                .Select(price => new PriceBand(price.DayType, price.StartMinute, price.EndMinute, price.PricePerHour)).ToArray(),
            Existing = db.Bookings.AsNoTracking()
                .Where(b => b.CourtId == court.Id && b.StartTime >= dayStart && b.StartTime < nextDay &&
                    b.Status != BookingStatus.Cancelled && x.Id == customer.MembershipTierId)
                .Select(b => new ExistingBookingInterval(b.Id, b.CourtId, b.StartTime, b.EndTime, b.Status)).ToArray()
        }).SingleOrDefaultAsync(ct);
        if (preview is null) return Result<BookingPreview>.Fail(InvalidSettings);
        var valid = BookingOccupancyRules.Validate(court.Id, time, preview.Existing);
        return valid.IsSuccess ? Price(preview.DiscountPercent, preview.Prices) : Result<BookingPreview>.Fail(valid.Error);

        Result<BookingPreview> Price(decimal discountPercent, PriceBand[] rules)
        {
            var quote = PricingCalculator.Calculate(time, rules,
                new(walkIn ? BookingType.WalkIn : channel == BookingChannel.System ? BookingType.Fixed : BookingType.Single,
                    customer.IsWalkIn, discountPercent, settings.DepositPercent));
            return quote.Data is { } priced
                ? Result<BookingPreview>.Ok(new(court, priced)
                    { OnlineTerms = channel == BookingChannel.Online ? OnlineBookingTerms.From(priced, settings) : null })
                : Result<BookingPreview>.Fail(quote.Error!);
        }
    }

    internal static Booking BuildBooking(BookingSlot slot, int customer, int actor, BookingChannel channel,
        BookingContact contact, SettingsSnapshot settings, BookingPriceQuote quote, string code, DateTime now,
        BookingType type = BookingType.Single, int? fixedScheduleId = null)
    {
        var pending = quote.DepositAmount > 0;
        var depositWindow = TimeSpan.FromHours(settings.DepositDeadlineHours);
        DateTime? deadline = pending && channel == BookingChannel.Online
            ? slot.Times.Start - now <= depositWindow ? slot.Times.Start : now.Add(depositWindow)
            : null;
        return new Booking
        {
            BookingCode = code, CourtId = slot.CourtId, CustomerId = customer, CreatedByUserId = actor, CreatedAt = now,
            StartTime = quote.Interval.Start, EndTime = quote.Interval.End, Channel = channel, BookingType = type,
            FixedScheduleId = fixedScheduleId,
            Status = type == BookingType.WalkIn ? BookingStatus.CheckedIn : pending ? BookingStatus.Pending : BookingStatus.Confirmed,
            CheckedInAt = type == BookingType.WalkIn ? now : null,
            ContactName = contact.Name!, ContactPhone = contact.Phone, Notes = contact.Notes,
            OriginalAmount = quote.OriginalAmount, DiscountPercent = quote.DiscountPercent, FinalAmount = quote.FinalAmount,
            DepositAmount = quote.DepositAmount, DepositPercentSnapshot = quote.DepositPercentSnapshot, PriceRevision = 1,
            DepositDeadlineHoursSnapshot = settings.DepositDeadlineHours, FreeCancelHoursSnapshot = settings.FreeCancelHours,
            NoShowGraceMinutesSnapshot = settings.NoShowGraceMinutes, BankTransferGraceMinutesSnapshot = settings.BankTransferGraceMinutes,
            DepositDeadlineAt = deadline, HoldExpiresAt = deadline
        };
    }
}

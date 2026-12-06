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

internal sealed partial class SqlBookingReversals(ManagementStore store, ICurrentUser current, IClock clock,
    BookingNotifications? notifications = null)
    : IBookingReversalService, IInvoiceService
{
    internal const string CancelOperation = "CancelBooking";
    internal const string RequestOperation = "RequestRefund";
    internal const string ApproveOperation = "ApproveRefund";
    internal const string RejectOperation = "RejectRefund";
    internal const string SettleOperation = "SettleRefund";
    internal static readonly Error Missing = new("BKG_NOT_FOUND", "Không tìm thấy hồ sơ.");
    private static readonly Error Stale = new("BKG_STALE", "Hồ sơ đã thay đổi. Vui lòng tải lại.");
    private static readonly Error Busy = new("BKG_CONCURRENCY", "Hồ sơ đang được xử lý. Vui lòng thử lại.");
    private static readonly Error Failed = new("BKG_UNEXPECTED", "Chưa thể xử lý hồ sơ.");
    private static readonly Error ReceiptMissing = new("PAY_RECEIPT_MISSING", "Chưa thấy biên nhận. Hãy đối soát trước khi thao tác lại.");

    public Task<Result<CancellationPreview>> PreviewAsync(int bookingId, BookingChannel channel, CancellationToken ct) =>
        ReadAsync(new(new(bookingId, null), null), channel, false, async (db, _, location) =>
        {
            var booking = await db.Bookings.AsNoTracking().SingleAsync(x => x.Id == location.Source.BookingId, ct);
            return await QuoteAsync(db, booking, location.BranchId!.Value, LocalSecond(clock.Now), ct);
        }, ct);

    public Task<Result<ReversalResult>> CancelAsync(BookingMutation request, BookingChannel channel, string? reason, CancellationToken ct,
        CancellationAmounts? confirmedAmounts = null)
    {
        if (!BookingRequest.IsValidText(reason))
            return FailAsync<ReversalResult>(Invalid);
        reason = ManagementStore.Clean(reason);
        if (channel == BookingChannel.Online && reason.Length == 0)
            reason = "Khách hủy đặt sân";
        if (!ManagementStore.ValidText(reason, 250))
            return FailAsync<ReversalResult>(Invalid);
        return ExecuteAsync(new(new(request.BookingId, null), null), channel, CancelOperation, request.RequestKey,
            request.RowVersion, request.CorrelationId, new { request.BookingId, Channel = channel, Reason = reason, confirmedAmounts },
            async (db, actor, location, version, now) =>
            {
                var booking = await db.Bookings.SingleAsync(x => x.Id == location.Source.BookingId, ct);
                if (!ManagementStore.SameVersion(booking.RowVersion, version))
                    return Result<ReversalReceipt>.Fail(Stale);
                var quote = await QuoteAsync(db, booking, location.BranchId!.Value, now, ct);
                if (quote.Data is not { Eligible: true } preview)
                    return Result<ReversalReceipt>.Fail(quote.Error ?? BookingReversalRules.InvalidState);
                if (confirmedAmounts is not null && preview.Amounts != confirmedAmounts)
                    return Result<ReversalReceipt>.Fail(Stale);

                var previous = booking.Status;
                var refund = ApplyCancellation(db, booking, preview.Amounts, actor.Id, reason, now);
                await db.SaveChangesAsync(ct);
                return Result<ReversalReceipt>.Ok(new(CancelOperation, booking.Id, null, refund?.Id, null, refund?.Status,
                    preview.Amounts.NewRefund, now, PreviousBookingStatus: previous, Cancellation: preview.Amounts));
            }, ct);
    }

    internal static RefundRequest? ApplyCancellation(AppDbContext db, Booking booking, CancellationAmounts amounts,
        int actorId, string reason, DateTime now)
    {
        booking.Status = BookingStatus.Cancelled;
        booking.CancelledAt = now;
        booking.CancelReason = reason;
        booking.UpdatedAt = now;
        return amounts.NewRefund > 0
            ? AddRefund(db, new(booking.Id, null), amounts.NewRefund, "Hoàn theo chính sách hủy", actorId, now) : null;
    }

    internal static async Task<Result<CancellationPreview>> QuoteAsync(AppDbContext db, Booking booking, int branchId, DateTime now,
        CancellationToken ct)
    {
        if (CancellationDeadline(booking) is not { } deadline)
            return Result<CancellationPreview>.Fail(BookingLifecycleRules.InvalidLedger);
        var (balance, paid) = await BookingBalanceAsync(db, booking, ct);
        var amounts = BookingReversalRules.Terminate(BookingTermination.Voluntary, balance, paid, now <= deadline);
        return amounts.Data is { } value
            ? Result<CancellationPreview>.Ok(new(booking.Id, booking.BookingCode, Convert.ToBase64String(booking.RowVersion),
                booking.Status, booking.StartTime, deadline, now,
                now >= booking.CreatedAt && BookingReversalRules.CanCancel(booking.Status, booking.StartTime, now),
                value, branchId, booking.CancelledAt, booking.CancelReason))
            : Result<CancellationPreview>.Fail(amounts.Error!);
    }

    public Task<Result<ReversalResult>> RecoverAsync(string operation, int? bookingId, long? bankTransactionId, int? refundId,
        BookingChannel channel, string key, CancellationToken ct)
    {
        if (!BookingRequest.IsValidKey(key) || operation switch
            {
                CancelOperation => bookingId is not > 0 || bankTransactionId is not null || refundId is not null,
                RequestOperation => !new RefundSource(bookingId, bankTransactionId).IsValid || refundId is not null,
                ApproveOperation or RejectOperation or SettleOperation => refundId is not > 0 || bookingId is not null || bankTransactionId is not null,
                _ => true
            })
            return FailAsync<ReversalResult>(Invalid);
        if (operation != CancelOperation && channel != BookingChannel.Counter)
            return FailAsync<ReversalResult>(Forbidden);
        return RecoverCoreAsync(new(new(bookingId, bankTransactionId), refundId), channel, operation, key, null, ct);
    }

    private async Task<Result<ReversalResult>> ExecuteAsync(Target target, BookingChannel channel, string operation, string key,
        string rowVersion, Guid correlation, object payload,
        Func<AppDbContext, User, Location, byte[], DateTime, Task<Result<ReversalReceipt>>> change, CancellationToken ct,
        object? auditDetails = null)
    {
        if (!BookingRequest.IsValidKey(key) || BookingLifecycleRequest.ParseVersion(rowVersion) is not { } version ||
            correlation == Guid.Empty || !target.IsValid)
            return Result<ReversalResult>.Fail(Invalid);
        if (current.Identity is not { } identity || string.IsNullOrEmpty(current.SessionBinding))
            return Result<ReversalResult>.Fail(Forbidden);

        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, Payload = payload })));
        var receipt = ReceiptScope.Create(identity.Id, key, hash, operation);
        for (var retry = 0; ; retry++)
        {
            var committing = false;
            ScheduleChange? impact = null;
            try
            {
                var result = await WithSourceAsync(target, channel, RequiresManager(operation, target), receipt,
                    async (db, actor, location) =>
                    {
                        var replay = await ReadReceiptAsync(db, actor, location, target, receipt, hash, ct);
                        if (replay is not null)
                            return replay;
                        var now = LocalSecond(clock.Now);
                        var changed = await change(db, actor, location, version, now);
                        if (changed.Data is not { } facts)
                            return Result<ReversalResult>.Fail(changed.Error!);
                        var audit = store.Record(db, actor, ActionName(operation), target.RefundId ?? facts.RefundId ?? facts.BookingId,
                            correlation, after: new { Result = facts, Evidence = auditDetails }, now: now);
                        if (operation is CancelOperation or PrintOperation)
                            audit.EntityId = facts.BookingId?.ToString(CultureInfo.InvariantCulture);
                        receipt.AttachResult(audit, facts);
                        await db.SaveChangesAsync(ct);
                        if (location.BranchId is int branch && facts.BookingId is int id &&
                            operation is CancelOperation or RequestOperation or RejectOperation or SettleOperation &&
                            db.Bookings.Local.SingleOrDefault(x => x.Id == id) is { } booking)
                            impact = new(branch, DateOnly.FromDateTime(booking.StartTime));
                        return Result<ReversalResult>.Ok(new(facts, false));
                    }, () => committing = true, ct);
                if (committing && result?.IsSuccess == true && impact is not null && notifications is not null)
                    await notifications.PublishAsync([impact]);
                if (result is not null)
                    return result;
            }
            catch (Exception ex) when (committing && (BookingSqlFailures.IsUncertainCommit(ex) || ex is OperationCanceledException) ||
                                       !ct.IsCancellationRequested && BookingSqlFailures.IsReceiptDuplicate(ex))
            {
                if (ct.IsCancellationRequested && (notifications is null || impact is null))
                    ct.ThrowIfCancellationRequested();
                using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var recovered = await RecoverCoreAsync(target, channel, operation, key, hash, ct.IsCancellationRequested ? recovery.Token : ct);
                if (committing && recovered.IsSuccess && impact is not null && notifications is not null)
                    await notifications.PublishAsync([impact]);
                ct.ThrowIfCancellationRequested();
                return recovered;
            }
            catch (Exception ex) when (BookingSqlFailures.IsTransient(ex) || ex is DbUpdateConcurrencyException)
            {
                if (retry >= BookingSqlFailures.MaximumRetries)
                    return Result<ReversalResult>.Fail(Busy);
            }
            catch (Exception ex) when (BookingSqlFailures.IsDatabaseFailure(ex))
            {
                return Result<ReversalResult>.Fail(Failed);
            }
            if (retry >= BookingSqlFailures.MaximumRetries)
                return Result<ReversalResult>.Fail(Busy);
            await Task.Delay(BookingSqlFailures.Backoff(retry), ct);
        }
    }

    private Task<Result<ReversalResult>> RecoverCoreAsync(Target target, BookingChannel channel, string operation, string key,
        string? hash, CancellationToken ct)
    {
        if (current.Identity is not { } identity)
            return FailAsync<ReversalResult>(Forbidden);
        var scope = ReceiptScope.Create(identity.Id, key, hash ?? "", operation);
        return ReadAsync(target, channel, RequiresManager(operation, target), async (db, actor, location) =>
            await ReadReceiptAsync(db, actor, location, target, scope, hash, ct) ??
            Result<ReversalResult>.Fail(hash is null ? ReceiptMissing : OutcomeUnknown), ct, scope);
    }

    private async Task<Result<T>> ReadAsync<T>(Target target, BookingChannel channel, bool manager,
        Func<AppDbContext, User, Location, Task<Result<T>>> read, CancellationToken ct, ReceiptScope? scope = null)
    {
        if (!target.IsValid)
            return Result<T>.Fail(Invalid);
        for (var retry = 0; retry <= BookingSqlFailures.MaximumRecoveryRetries; retry++)
        {
            try
            {
                var result = await WithSourceAsync(target, channel, manager, scope, read, null, ct);
                if (result is not null)
                    return result;
            }
            catch (Exception ex) when (BookingSqlFailures.IsTransient(ex)) { }
            catch (Exception ex) when (BookingSqlFailures.IsDatabaseFailure(ex))
            {
                return Result<T>.Fail(scope is null ? Failed : OutcomeUnknown);
            }
            await Task.Delay(BookingSqlFailures.Backoff(retry), ct);
        }
        return Result<T>.Fail(scope is null ? Busy : OutcomeUnknown);
    }

    private async Task<Result<T>?> WithSourceAsync<T>(Target target, BookingChannel channel, bool manager, ReceiptScope? scope,
        Func<AppDbContext, User, Location, Task<Result<T>>> work, Action? markCommit, CancellationToken ct)
    {
        if (current.Identity is not { } identity || string.IsNullOrEmpty(current.SessionBinding))
            return Result<T>.Fail(Forbidden);
        await using var db = await store.OpenAsync(ct);
        var candidate = await LocateAsync(db, target, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (scope is not null)
            await LockAsync(db, [scope.Resource], ct);
        if (scope?.Operation is RequestOperation or ApproveOperation or RejectOperation or SettleOperation)
            await LockAsync(db, [BranchManagement.ReceivingAccounts, SystemConfigurationLocks.Tiers], ct, shared: true);
        await LockAsync(db, [ManagementStore.Resource("User", identity.Id)], ct);
        var actor = await ActorAsync(store, db, channel, LocalSecond(clock.Now), ct);
        if (actor is null || actor.Id != identity.Id || manager && actor.Role is not (Role.Manager or Role.Admin))
            return Result<T>.Fail(Forbidden);
        if (candidate is null)
            return Result<T>.Fail(Missing);
        if (actor.Role != Role.Customer && !InScope(actor, candidate.BranchId))
            return Result<T>.Fail(Forbidden);

        if (candidate.BranchId is int branch)
            await LockAsync(db, [ManagementStore.Resource("Branch", branch)], ct, shared: true);
        if (candidate.CustomerId is int customer)
            await LockAsync(db, [ManagementStore.Resource("Customer", customer)], ct);
        if (candidate.CourtId is int court)
            await LockAsync(db, [ManagementStore.Resource("Court", court)], ct);
        if (candidate.FixedScheduleId is int fixedId)
            await LockAsync(db, [ManagementStore.Resource("FixedSchedule", fixedId)], ct);
        if (candidate.Source.BookingId is int booking)
            await LockAsync(db, [ManagementStore.Resource("Booking", booking)], ct);
        if (candidate.Source.BankTransactionId is long bank)
            await LockAsync(db, [$"AeroZone:BankTransaction:{bank.ToString(CultureInfo.InvariantCulture)}"], ct);
        if (target.RefundId is int refund)
            await LockAsync(db, [ManagementStore.Resource("RefundRequest", refund)], ct);
        if (await LocateAsync(db, target, ct) != candidate)
            return null;
        if (!await AuthorizedAsync(db, actor, candidate, ct))
            return Result<T>.Fail(actor.Role == Role.Customer ? Missing : Forbidden);

        var result = await work(db, actor, candidate);
        if (markCommit is not null && result.Data is ReversalResult { IsReplay: false })
        {
            markCommit();
            await transaction.CommitAsync(ct);
        }
        return result;
    }

    private static async Task<Location?> LocateAsync(AppDbContext db, Target target, CancellationToken ct)
    {
        var source = target.Source;
        if (target.RefundId is int id)
        {
            var actual = await db.RefundRequests.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new RefundSource(x.BookingId, x.BankTransactionId)).SingleOrDefaultAsync(ct);
            if (actual is null || !actual.IsValid)
                return null;
            source = actual;
        }
        if (source.BookingId is int bookingId)
            return await (from booking in db.Bookings.AsNoTracking()
                          join court in db.Courts.AsNoTracking() on booking.CourtId equals court.Id
                          where booking.Id == bookingId
                          select new Location(source, court.BranchId, booking.CustomerId, court.Id, booking.FixedScheduleId))
                .SingleOrDefaultAsync(ct);
        return await db.BankTransactions.AsNoTracking().Where(x => x.Id == source.BankTransactionId)
            .Select(x => new Location(source, x.BranchId, null, null, null)).SingleOrDefaultAsync(ct);
    }

    private static Task<bool> AuthorizedAsync(AppDbContext db, User actor, Location location, CancellationToken ct) =>
        actor.Role == Role.Customer ? OwnedCustomer(db, actor.Id).AnyAsync(x => x.Id == location.CustomerId, ct)
            : Task.FromResult(InScope(actor, location.BranchId));

    private static bool InScope(User actor, int? branch) => actor.Role == Role.Admin || branch is int id && actor.BranchId == id;
    private static bool RequiresManager(string operation, Target target) =>
        operation is ApproveOperation or RejectOperation or SettleOperation ||
        operation == RequestOperation && target.Source.BankTransactionId is not null;
    private static Task<Result<T>> FailAsync<T>(Error error) => Task.FromResult(Result<T>.Fail(error));
    private static DateTime? CancellationDeadline(Booking booking) =>
        booking.FreeCancelHoursSnapshot is >= 1 and <= 168 &&
        booking.StartTime.Ticks >= TimeSpan.FromHours(booking.FreeCancelHoursSnapshot).Ticks
            ? booking.StartTime.AddHours(-booking.FreeCancelHoursSnapshot) : null;

    private static string ActionName(string operation) => operation switch
    {
        CancelOperation => "Booking.Cancelled",
        RequestOperation => "RefundRequest.Requested",
        ApproveOperation => "RefundRequest.Approved",
        RejectOperation => "RefundRequest.Rejected",
        SettleOperation => "RefundRequest.Settled",
        PrintOperation => "Invoice.Print",
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    private static async Task<Result<ReversalResult>?> ReadReceiptAsync(AppDbContext db, User actor, Location location,
        Target target, ReceiptScope scope, string? hash, CancellationToken ct)
    {
        var stored = await BookingReceipts.ReadAsync(db, scope, ct);
        if (stored is null)
            return null;
        ReversalReceipt? facts;
        try
        {
            facts = stored.ResultJson is { Length: > 0 and <= 2048 } json ? JsonSerializer.Deserialize<ReversalReceipt>(json) : null;
        }
        catch (JsonException)
        {
            return Result<ReversalResult>.Fail(InvalidReceipt);
        }
        var entity = scope.Operation is CancelOperation or PrintOperation ? facts?.BookingId : facts?.RefundId;
        if (stored.UserId != actor.Id || stored.Outcome != AuditOutcome.Succeeded || facts is null ||
            facts.Operation != scope.Operation || entity is not > 0 ||
            stored.EntityType != ActionName(scope.Operation).Split('.')[0] ||
            stored.EntityId != entity.Value.ToString(CultureInfo.InvariantCulture))
            return Result<ReversalResult>.Fail(InvalidReceipt);

        var originalSource = new RefundSource(facts.BookingId, facts.BankTransactionId);
        if (originalSource != location.Source || target.RefundId is int refund && refund != facts.RefundId)
        {
            var original = await LocateAsync(db, new(originalSource, null), ct);
            return Result<ReversalResult>.Fail(original is not null &&
                (!RequiresManager(scope.Operation, new(originalSource, null)) || actor.Role is Role.Admin or Role.Manager) &&
                await AuthorizedAsync(db, actor, original, ct) && hash is not null
                ? Conflict : Missing);
        }
        if (facts.RefundId is int refundId && !await RefundsFor(db, originalSource).AnyAsync(x =>
            x.Id == refundId && x.Amount == facts.Amount &&
            (scope.Operation != SettleOperation || x.Status == RefundStatus.Completed && x.PaymentId == facts.PaymentId &&
                x.SettledAt == (facts.ActualPaidAt ?? facts.RecordedAt) && x.ResolvedAt == facts.RecordedAt), ct))
            return Result<ReversalResult>.Fail(InvalidReceipt);
        return hash is not null && !string.Equals(hash, stored.RequestHash, StringComparison.Ordinal)
            ? Result<ReversalResult>.Fail(Conflict) : Result<ReversalResult>.Ok(new(facts, true));
    }

    private sealed record Target(RefundSource Source, int? RefundId)
    {
        internal bool IsValid => RefundId is > 0 || RefundId is null && Source.IsValid;
    }

    private sealed record Location(RefundSource Source, int? BranchId, int? CustomerId, int? CourtId, int? FixedScheduleId);
}

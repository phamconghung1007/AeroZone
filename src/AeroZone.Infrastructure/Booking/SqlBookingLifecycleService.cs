using System.Data;
using System.Globalization;
using System.Text.Json;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Domain.Entities;
using AeroZone.Infrastructure.Management;
using AeroZone.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using static AeroZone.Infrastructure.Bookings.BookingReads;
using static AeroZone.Infrastructure.Bookings.BookingReceipts;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Bookings;

internal sealed partial class SqlBookingLifecycleService(ManagementStore store, ICurrentUser current, IClock clock,
    ILogger<SqlBookingLifecycleService> logger, BookingNotifications? notifications = null) : IBookingLifecycleService
{
    private const string RecordDeposit = "RecordDeposit";
    private const string CheckIn = "CheckInBooking";
    private static readonly Error Missing = new("BKG_NOT_FOUND", "Không tìm thấy đơn đặt sân.");
    private static readonly Error Stale = new("BKG_STALE", "Đơn đã thay đổi. Vui lòng tải lại và kiểm tra trước khi thao tác.");
    private static readonly Error Busy = new("BKG_CONCURRENCY", "Đơn đang được xử lý. Vui lòng kiểm tra lại.");
    private static readonly Error WriteFailed = new("BKG_UNEXPECTED", "Chưa thể lưu thay đổi của đơn.");
    private static readonly Error ReceiptMissing = new("PAY_RECEIPT_MISSING", "Chưa thấy bản ghi cho yêu cầu này. Hãy kiểm tra lịch sử trước khi ghi thêm.");

    public Task<Result<BookingLifecycleResult>> RecordDepositAsync(BookingMutation request, decimal amount, PaymentMethod method,
        CancellationToken ct, DepositEvidence? evidence = null)
    {
        var normalized = BookingLifecycleRequest.NormalizeEvidence(evidence);
        return ExecuteAsync(request, RecordDeposit, BookingLifecycleRequest.HashDeposit(request.BookingId, amount, method, normalized),
            new DepositInput(amount, method, normalized), ct);
    }

    public Task<Result<BookingLifecycleResult>> CheckInAsync(BookingMutation request, CancellationToken ct) =>
        ExecuteAsync(request, CheckIn, BookingLifecycleRequest.HashCheckIn(request.BookingId), null, ct);

    public Task<Result<BookingLifecycleResult>> RecoverDepositAsync(int bookingId, string requestKey, CancellationToken ct)
    {
        if (current.Identity is not { Role: Role.Admin or Role.Manager or Role.Staff } actor || string.IsNullOrEmpty(current.SessionBinding))
            return Task.FromResult(Result<BookingLifecycleResult>.Fail(Forbidden));
        if (bookingId <= 0 || !BookingRequest.IsValidKey(requestKey))
            return Task.FromResult(Result<BookingLifecycleResult>.Fail(Invalid));
        return RecoverAsync(bookingId, ReceiptScope.Create(actor.Id, requestKey, "", RecordDeposit), ct, statusOnly: true);
    }

    private async Task<Result<BookingLifecycleResult>> ExecuteAsync(BookingMutation request, string operation, string hash,
        DepositInput? deposit, CancellationToken ct, BookingSettlement? settlement = null)
    {
        ct.ThrowIfCancellationRequested();
        var version = BookingLifecycleRequest.ParseVersion(request.RowVersion);
        var identity = current.Identity;
        var validation = identity is { Role: Role.Admin or Role.Manager or Role.Staff } &&
            (operation != Adjust || identity.Role != Role.Staff) && !string.IsNullOrEmpty(current.SessionBinding)
            ? Validate(request, version, deposit) ?? (settlement is null ? null : BookingLifecycleRequest.ValidateSettlement(settlement,
                Enum.Parse<SettlementOperation>(operation)))
            : Forbidden;
        var action = operation switch
        {
            RecordDeposit => "Booking.DepositRecorded",
            Complete => "Booking.FinalSettlement",
            Adjust => "Booking.CompletedPaymentAdjusted",
            _ => "Booking.CheckedIn"
        };
        var result = validation is null
            ? await WriteAsync(request, ReceiptScope.Create(identity!.Id, request.RequestKey, hash, operation), action, version!, deposit,
                settlement, ct)
            : Result<BookingLifecycleResult>.Fail(validation);

        if (result.Error is { } failure && failure != OutcomeUnknown)
        {
            try
            {
                await using var auditDb = await store.OpenAsync(ct);
                var actor = identity is null ? null : await auditDb.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == identity.Id, ct);
                store.Record(auditDb, actor, action, null, request.CorrelationId, after: new { Reason = failure.Code },
                    outcome: failure == Forbidden ? AuditOutcome.Denied : AuditOutcome.Failed, now: LocalSecond(clock.Now));
                await auditDb.SaveChangesAsync(ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
            {
                logger.LogWarning("Could not record the final outcome of a rejected booking lifecycle request.");
            }
        }

        return result;
    }

    private async Task<Result<BookingLifecycleResult>> WriteAsync(BookingMutation request, ReceiptScope scope, string action,
        byte[] version, DepositInput? deposit, BookingSettlement? settlement, CancellationToken ct)
    {
        for (var retry = 0; ; retry++)
        {
            ScheduleChange? committing = null;
            try
            {
                var result = await WithBookingAsync(request.BookingId, scope, async (db, actor, booking) =>
                {
                    var replay = await ReplayAsync(db, actor, booking, scope, ct);
                    if (replay is not null)
                        return replay;
                    if (!ManagementStore.SameVersion(booking.RowVersion, version))
                        return Result<BookingLifecycleResult>.Fail(Stale);
                    return settlement is null
                        ? await ApplyAsync(db, actor, booking, request, scope, action, deposit, ct)
                        : await ApplySettlementAsync(db, actor, booking, scope, action, settlement, clock.Now, store, ct);
                }, change => committing = change, ct, transfer: (settlement?.Method ?? deposit?.Method) == PaymentMethod.BankTransfer);
                if (committing is not null && result?.IsSuccess == true && notifications is not null)
                    await notifications.PublishAsync([committing]);
                if (result is not null)
                    return result;
            }
            catch (Exception error) when (committing is not null &&
                (BookingSqlFailures.IsUncertainCommit(error) || error is OperationCanceledException))
            {
                if (ct.IsCancellationRequested && notifications is null)
                    ct.ThrowIfCancellationRequested();
                using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var recovered = await RecoverAsync(request.BookingId, scope, ct.IsCancellationRequested ? recovery.Token : ct);
                if (recovered.IsSuccess && notifications is not null)
                    await notifications.PublishAsync([committing]);
                ct.ThrowIfCancellationRequested();
                return recovered;
            }
            catch (DbUpdateConcurrencyException) when (!ct.IsCancellationRequested)
            {
                return Result<BookingLifecycleResult>.Fail(Stale);
            }
            catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsReceiptDuplicate(error))
            {
                return await RecoverAsync(request.BookingId, scope, ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
            {
                if (!BookingSqlFailures.IsTransient(error))
                    return Result<BookingLifecycleResult>.Fail(WriteFailed);
            }

            if (retry == BookingSqlFailures.MaximumRetries)
                return Result<BookingLifecycleResult>.Fail(Busy);
            await Task.Delay(BookingSqlFailures.Backoff(retry), ct);
        }
    }

    private async Task<Result<BookingLifecycleResult>> RecoverAsync(int id, ReceiptScope scope, CancellationToken ct, bool statusOnly = false)
    {
        for (var retry = 0; ; retry++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var result = await WithBookingAsync(id, scope, async (db, actor, booking) =>
                    await ReplayAsync(db, actor, booking, scope, ct, statusOnly) ?? Result<BookingLifecycleResult>.Fail(statusOnly
                        ? ReceiptMissing
                        : OutcomeUnknown), null, ct);
                if (result is not null)
                    return result;
            }
            catch (Exception error) when (!ct.IsCancellationRequested && BookingSqlFailures.IsDatabaseFailure(error))
            {
                if (!BookingSqlFailures.IsTransient(error))
                    return Result<BookingLifecycleResult>.Fail(OutcomeUnknown);
            }

            if (retry == BookingSqlFailures.MaximumRecoveryRetries)
                return Result<BookingLifecycleResult>.Fail(OutcomeUnknown);
            await Task.Delay(BookingSqlFailures.Backoff(retry), ct);
        }
    }

    private async Task<Result<BookingLifecycleResult>?> WithBookingAsync(int id, ReceiptScope scope,
        Func<AppDbContext, User, Booking, Task<Result<BookingLifecycleResult>>> work, Action<ScheduleChange>? markCommit, CancellationToken ct,
        bool transfer = false)
    {
        if (current.Identity is not { Role: Role.Admin or Role.Manager or Role.Staff } identity ||
            string.IsNullOrEmpty(current.SessionBinding) || scope.Operation == Adjust && identity.Role == Role.Staff)
            return Result<BookingLifecycleResult>.Fail(Forbidden);
        await using var db = await store.OpenAsync(ct);
        var candidate = await LocationAsync(db, id, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        await LockAsync(db, [scope.Resource], ct);
        var configuration = new List<string>(2);
        if (transfer)
            configuration.Add(BranchManagement.ReceivingAccounts);
        if (IsSettlement(scope.Operation))
            configuration.Add(SystemConfigurationLocks.Tiers);
        await LockAsync(db, configuration, ct, shared: true);
        await LockAsync(db, [ManagementStore.Resource("User", identity.Id)], ct);
        var actor = await ActorAsync(store, db, BookingChannel.Counter, LocalSecond(clock.Now), ct);
        if (actor is null || actor.Id != identity.Id || scope.Operation == Adjust && actor.Role == Role.Staff)
            return Result<BookingLifecycleResult>.Fail(Forbidden);
        if (candidate is null)
            return Result<BookingLifecycleResult>.Fail(Missing);
        if (!ManagementStore.InBranch(actor, candidate.BranchId))
            return Result<BookingLifecycleResult>.Fail(Forbidden);

        await LockAsync(db, [ManagementStore.Resource("Branch", candidate.BranchId)], ct, shared: !transfer);
        await LockAsync(db, [ManagementStore.Resource("Customer", candidate.CustomerId)], ct);
        await LockAsync(db, [ManagementStore.Resource("Court", candidate.CourtId)], ct);
        if (candidate.FixedScheduleId is int fixedId)
            await LockAsync(db, [ManagementStore.Resource("FixedSchedule", fixedId)], ct);
        await LockAsync(db, [ManagementStore.Resource("Booking", id)], ct);
        if (await LocationAsync(db, id, ct) != candidate)
            return null;
        var booking = await db.Bookings.SingleAsync(x => x.Id == id, ct);
        var result = await work(db, actor, booking);
        if (markCommit is not null && result.Data is { IsReplay: false })
        {
            markCommit(new(candidate.BranchId, DateOnly.FromDateTime(booking.StartTime)));
            await transaction.CommitAsync(ct);
        }
        return result;
    }

    private async Task<Result<BookingLifecycleResult>> ApplyAsync(AppDbContext db, User actor, Booking booking,
        BookingMutation request, ReceiptScope scope, string action, DepositInput? deposit, CancellationToken ct)
    {
        var before = new { booking.Status, booking.PaidAmount, booking.CheckedInAt };
        var reserved = await ReservedAsync(db, booking.Id, ct);
        var balance = new BookingDepositBalance(booking.FinalAmount, booking.DepositAmount, booking.PaidAmount, reserved);
        Payment? payment = null;
        DateTime accepted;
        if (deposit is not null)
        {
            if (deposit.Method == PaymentMethod.BankTransfer &&
                await ValidateTransferAsync(db, booking, deposit.Evidence!, ct) is { } transferError)
                return Result<BookingLifecycleResult>.Fail(transferError);
            var ledger = await db.Payments.Where(x => x.BookingId == booking.Id)
                .SumAsync(x => x.PaymentType == PaymentType.Refund ? -x.Amount : x.Amount, ct);
            var now = clock.Now;
            var plan = BookingLifecycleRules.PlanDeposit(booking.BookingType, booking.Status, balance, ledger, deposit.Amount, deposit.Method);
            if (plan.Data is not { } planned)
                return Result<BookingLifecycleResult>.Fail(plan.Error!);
            var deadline = BookingLifecycleRules.CheckDepositDeadline(booking.Channel, booking.CreatedAt, booking.StartTime,
                booking.DepositDeadlineAt, booking.HoldExpiresAt, now, booking.PayRef is not null);
            if (deadline is not null)
                return Result<BookingLifecycleResult>.Fail(deadline);
            accepted = LocalSecond(now);
            var receivedAt = accepted;
            if (deposit.Evidence?.ActualReceivedAt is { } actual)
            {
                if (actor.Role == Role.Staff || actual > now || !TryReceiptTime(actual, booking.CreatedAt, out receivedAt))
                    return Result<BookingLifecycleResult>.Fail(new("PAY_EVIDENCE_TIME", "Thời điểm thực nhận không hợp lệ hoặc ngoài quyền ghi nhận.", "actualReceivedAt"));
            }
            payment = new Payment
            {
                BookingId = booking.Id, Amount = deposit.Amount, PaymentMethod = deposit.Method,
                PaymentType = PaymentType.Deposit, PaymentTime = receivedAt, CreatedByUserId = actor.Id,
                ReferenceCode = deposit.Evidence?.ReferenceCode, BankBinSnapshot = deposit.Evidence?.BankBin,
                BankAccountNumberSnapshot = deposit.Evidence?.AccountNumber
            };
            db.Payments.Add(payment);
            // Materialize the immutable Payment ID for the receipt inside the same transaction.
            await db.SaveChangesAsync(ct);
            booking.PaidAmount = planned.Balance.PaidAmount;
            booking.Status = planned.Status;
        }
        else
        {
            var decision = BookingLifecycleRules.PlanCheckIn(booking.BookingType, booking.Status, booking.StartTime,
                booking.EndTime, booking.NoShowGraceMinutesSnapshot, clock.Now);
            if (!decision.IsSuccess)
                return Result<BookingLifecycleResult>.Fail(decision.Error);
            accepted = decision.Data;
            if (booking.CheckedInAt is not null || accepted < booking.CreatedAt)
                return Result<BookingLifecycleResult>.Fail(new("BKG_INVALID_STATE", "Dữ liệu check-in của đơn chưa nhất quán."));
            booking.Status = BookingStatus.CheckedIn;
            booking.CheckedInAt = accepted;
        }

        booking.UpdatedAt = accepted;
        await db.SaveChangesAsync(ct);
        var audit = store.Record(db, actor, action, booking.Id, request.CorrelationId, before,
            new { booking.Status, booking.PaidAmount, booking.CheckedInAt, PaymentId = payment?.Id, ReceivedAt = payment?.PaymentTime,
                OperatorVerified = deposit?.Evidence?.OperatorVerified, BackdateReason = deposit?.Evidence?.BackdateReason }, now: accepted);
        scope.Attach(audit, booking.Id, payment?.Id);
        await db.SaveChangesAsync(ct);
        return Result<BookingLifecycleResult>.Ok(Project(booking, reserved, payment, isReplay: false));
    }

    private static async Task<Result<BookingLifecycleResult>?> ReplayAsync(AppDbContext db, User actor, Booking booking,
        ReceiptScope scope, CancellationToken ct, bool statusOnly = false)
    {
        var stored = await BookingReceipts.ReadAsync(db, scope, ct);
        if (stored is null)
            return null;
        if (IsSettlement(scope.Operation))
            return await ReplaySettlementAsync(db, actor, booking, scope, stored, ct, statusOnly);
        PaymentReceiptResult? result;
        try
        {
            result = stored.ResultJson is { Length: > 0 and <= 64 } json ? JsonSerializer.Deserialize<PaymentReceiptResult>(json) : null;
        }
        catch (JsonException)
        {
            return Result<BookingLifecycleResult>.Fail(OutcomeUnknown);
        }

        if (stored.UserId != actor.Id || stored.Outcome != AuditOutcome.Succeeded || stored.EntityType != "Booking" ||
            result is not { BookingId: > 0 } || stored.EntityId != result.BookingId.ToString(CultureInfo.InvariantCulture))
            return Result<BookingLifecycleResult>.Fail(OutcomeUnknown);
        if (statusOnly && result.BookingId != booking.Id)
            return Result<BookingLifecycleResult>.Fail(ReceiptMissing);
        if (result.BookingId != booking.Id && (await LocationAsync(db, result.BookingId, ct) is not { } original ||
                                               !ManagementStore.InBranch(actor, original.BranchId)))
            return Result<BookingLifecycleResult>.Fail(Forbidden);
        if (!statusOnly && !string.Equals(stored.RequestHash, scope.Hash, StringComparison.Ordinal))
            return Result<BookingLifecycleResult>.Fail(BookingReceipts.Conflict);
        if (result.BookingId != booking.Id)
            return Result<BookingLifecycleResult>.Fail(OutcomeUnknown);

        Payment? payment = null;
        if (scope.Operation == RecordDeposit && result.PaymentId is > 0)
            payment = await db.Payments.AsNoTracking().SingleOrDefaultAsync(x => x.Id == result.PaymentId &&
                x.BookingId == booking.Id && x.CreatedByUserId == actor.Id && x.PaymentType == PaymentType.Deposit, ct);
        if (scope.Operation == RecordDeposit && payment is null ||
            scope.Operation == CheckIn && (result.PaymentId is not null || booking.CheckedInAt is null))
            return Result<BookingLifecycleResult>.Fail(OutcomeUnknown);

        var reserved = await ReservedAsync(db, booking.Id, ct);
        return Result<BookingLifecycleResult>.Ok(Project(booking, reserved, payment, isReplay: true));
    }

    private static Error? Validate(BookingMutation request, byte[]? version, DepositInput? deposit)
    {
        if (request.BookingId <= 0 || request.CorrelationId == Guid.Empty)
            return Invalid;
        if (!BookingRequest.IsValidKey(request.RequestKey))
            return new("VAL_FORMAT", "Khóa yêu cầu không hợp lệ.", "idempotencyKey");
        if (version is null)
            return new("VAL_FORMAT", "Phiên bản đơn không hợp lệ.", "rowVersion");
        return deposit is null ? null : BookingLifecycleRules.ValidateDepositInput(deposit.Amount, deposit.Method) ??
            BookingLifecycleRequest.ValidateEvidence(deposit.Method, deposit.Evidence);
    }

    private static BookingLifecycleResult Project(Booking booking, decimal reserved, Payment? payment, bool isReplay) =>
        new(booking.Id, booking.BookingCode, booking.Status, Convert.ToBase64String(booking.RowVersion),
            new(booking.FinalAmount, booking.DepositAmount, booking.PaidAmount, reserved), booking.CheckedInAt,
            payment is null ? null : new(payment.Id, payment.Amount, payment.PaymentMethod, payment.PaymentTime), isReplay);

    private static Task<BookingLocation?> LocationAsync(AppDbContext db, int id, CancellationToken ct) =>
        (from booking in db.Bookings.AsNoTracking()
         join court in db.Courts.AsNoTracking() on booking.CourtId equals court.Id
         where booking.Id == id
         select new BookingLocation(court.BranchId, booking.CustomerId, court.Id, booking.FixedScheduleId)).SingleOrDefaultAsync(ct);

    private static Task<decimal> ReservedAsync(AppDbContext db, int id, CancellationToken ct) =>
        db.RefundRequests.Where(x => x.BookingId == id && (x.Status == RefundStatus.Pending || x.Status == RefundStatus.Approved))
            .SumAsync(x => x.Amount, ct);

    private sealed record BookingLocation(int BranchId, int CustomerId, int CourtId, int? FixedScheduleId);
    private static bool TryReceiptTime(DateTimeOffset actual, DateTime createdAt, out DateTime receivedAt)
    {
        receivedAt = default;
        if (!CanConvertToLocal(actual))
            return false;
        receivedAt = LocalSecond(actual);
        return receivedAt >= createdAt;
    }

    private static bool CanConvertToLocal(DateTimeOffset time) => time.UtcTicks <= DateTime.MaxValue.Ticks - TimeSpan.FromHours(7).Ticks;

    private sealed record DepositInput(decimal Amount, PaymentMethod Method, DepositEvidence? Evidence);
}

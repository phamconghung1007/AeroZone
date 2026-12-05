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
using static AeroZone.Infrastructure.Bookings.BookingReads;
using static AeroZone.Infrastructure.Bookings.BookingReceipts;
using static AeroZone.Infrastructure.Security.SqlAuthenticationService;

namespace AeroZone.Infrastructure.Bookings;

internal sealed partial class SqlBookingLifecycleService
{
    private const string Complete = nameof(SettlementOperation.CompleteBooking);
    private const string Adjust = nameof(SettlementOperation.AdjustCompletedPayment);

    public Task<Result<BookingLifecycleResult>> SettleAsync(BookingSettlement request, SettlementOperation operation,
        CancellationToken ct)
    {
        var normalized = BookingLifecycleRequest.NormalizeSettlement(request);
        return ExecuteAsync(request.Mutation, operation.ToString(), BookingLifecycleRequest.HashSettlement(normalized, operation),
            null, ct, normalized);
    }

    public Task<Result<BookingLifecycleResult>> RecoverSettlementAsync(int bookingId, string requestKey,
        SettlementOperation operation, CancellationToken ct)
    {
        if (current.Identity is not { Role: Role.Admin or Role.Manager or Role.Staff } actor ||
            string.IsNullOrEmpty(current.SessionBinding) || operation == SettlementOperation.AdjustCompletedPayment && actor.Role == Role.Staff)
            return Task.FromResult(Result<BookingLifecycleResult>.Fail(Forbidden));
        if (!Enum.IsDefined(operation) || bookingId <= 0 || !BookingRequest.IsValidKey(requestKey))
            return Task.FromResult(Result<BookingLifecycleResult>.Fail(Invalid));
        return RecoverAsync(bookingId, ReceiptScope.Create(actor.Id, requestKey, "", operation.ToString()), ct, statusOnly: true);
    }

    private static bool IsSettlement(string operation) => operation is Complete or Adjust;

    private static async Task<Error?> ValidateTransferAsync(AppDbContext db, Booking booking, DepositEvidence evidence,
        CancellationToken ct)
    {
        if (booking.PayRef is not null)
            return new("PAY_INVALID_STATE", "Khoản chuyển có PayRef cần đi qua đối soát.");
        var location = await LocationAsync(db, booking.Id, ct);
        if (location is null || !await BranchManagement.OwnsReceivingAccountAsync(db, location.BranchId,
                evidence.BankBin!, evidence.AccountNumber!, ct))
            return new("PAY_BANK_EVIDENCE", "Chưa thể xác nhận tài khoản nhận thuộc chi nhánh.");
        if (await db.Payments.AnyAsync(x => x.PaymentMethod == PaymentMethod.BankTransfer &&
            (x.PaymentType == PaymentType.Deposit || x.PaymentType == PaymentType.Final) &&
            x.BankBinSnapshot == evidence.BankBin && x.BankAccountNumberSnapshot == evidence.AccountNumber &&
            EF.Functions.Collate(x.ReferenceCode!, "Latin1_General_100_BIN2") == evidence.ReferenceCode, ct))
            return new("PAY_DUPLICATE_TRANSFER", "Giao dịch chuyển khoản đã được ghi nhận.");
        return null;
    }

    private static async Task<Result<BookingLifecycleResult>> ApplySettlementAsync(AppDbContext db, User actor, Booking booking,
        ReceiptScope scope, string action, BookingSettlement request, DateTimeOffset now, ManagementStore store, CancellationToken ct)
    {
        var operation = Enum.Parse<SettlementOperation>(scope.Operation);
        var adjustment = operation == SettlementOperation.AdjustCompletedPayment;
        if (!CanConvertToLocal(now))
            return Result<BookingLifecycleResult>.Fail(new("BKG_INVALID_STATE", "Thời điểm ghi nhận không hợp lệ."));
        var accepted = LocalSecond(now);
        if (booking.CheckedInAt is not { } checkedInAt || checkedInAt < booking.CreatedAt || checkedInAt > accepted ||
            (adjustment ? booking.CompletedAt is not { } completedAt || completedAt < checkedInAt || completedAt > accepted
                        : booking.CompletedAt is not null))
            return Result<BookingLifecycleResult>.Fail(new("BKG_INVALID_STATE", "Dữ liệu vòng đời của đơn chưa nhất quán."));
        var reserved = await ReservedAsync(db, booking.Id, ct);
        var ledger = await db.Payments.Where(x => x.BookingId == booking.Id)
            .SumAsync(x => x.PaymentType == PaymentType.Refund ? -x.Amount : x.Amount, ct);
        var balance = new BookingDepositBalance(booking.FinalAmount, booking.DepositAmount, booking.PaidAmount, reserved);
        var result = BookingLifecycleRules.PlanSettlement(booking.BookingType, booking.Status, balance, ledger, request.Amount, operation);
        if (result.Data is not { } planned)
            return Result<BookingLifecycleResult>.Fail(result.Error!);

        var receivedAt = accepted;
        if (request.Evidence?.ActualReceivedAt is { } actual &&
            (actor.Role == Role.Staff || actual > now || !TryReceiptTime(actual, booking.CreatedAt, out receivedAt)))
            return Result<BookingLifecycleResult>.Fail(new("PAY_EVIDENCE_TIME",
                "Thời điểm thực nhận không hợp lệ hoặc ngoài quyền ghi nhận.", "actualReceivedAt"));
        if (request.Method == PaymentMethod.BankTransfer &&
            await ValidateTransferAsync(db, booking, request.Evidence!, ct) is { } transferError)
            return Result<BookingLifecycleResult>.Fail(transferError);

        var initial = !adjustment && planned.Status == BookingStatus.Completed;
        var loyaltyResult = await BookingLoyalty.ReadAsync(db, booking, planned, initial, ct);
        if (loyaltyResult.Data is not { } loyalty)
            return Result<BookingLifecycleResult>.Fail(loyaltyResult.Error!);
        if (adjustment)
        {
            var previous = BookingLoyaltyRules.Target(booking.Status, loyalty.Customer.IsWalkIn, booking.PaidAmount, booking.FinalAmount);
            if (!previous.IsSuccess || previous.Data != loyalty.ExistingBookingPoints)
                return Result<BookingLifecycleResult>.Fail(BookingLoyaltyRules.InvalidLedger);
        }

        Payment? payment = null;
        if (request.Method is { } method)
        {
            payment = new Payment
            {
                BookingId = booking.Id, Amount = request.Amount, PaymentMethod = method, PaymentType = PaymentType.Final,
                PaymentTime = receivedAt, CreatedByUserId = actor.Id, ReferenceCode = request.Evidence?.ReferenceCode,
                BankBinSnapshot = request.Evidence?.BankBin, BankAccountNumberSnapshot = request.Evidence?.AccountNumber
            };
            db.Payments.Add(payment);
            await db.SaveChangesAsync(ct);
        }

        var before = new { booking.Status, booking.PaidAmount, booking.CompletedAt, loyalty.Customer.TotalPoints,
            loyalty.Customer.MembershipTierId };
        booking.PaidAmount = planned.Balance.PaidAmount;
        booking.Status = planned.Status;
        booking.UpdatedAt = accepted;
        if (initial)
            booking.CompletedAt = accepted;
        var point = BookingLoyalty.Apply(db, booking, loyalty, actor.Id, accepted, initial,
            initial ? FormattableString.Invariant($"Award:{booking.Id}") : FormattableString.Invariant($"FinalPayment:{payment?.Id}"),
            initial ? "Hoàn tất đơn đặt sân" : "Điều chỉnh theo khoản quyết toán thực nhận");
        await db.SaveChangesAsync(ct);

        var upgraded = loyalty.CurrentTier.Id != loyalty.NextTier.Id;
        var receipt = new SettlementReceipt(booking.Id, payment?.Id, point?.Id, initial ? accepted : null,
            upgraded ? loyalty.CurrentTier.Id : null, upgraded ? loyalty.NextTier.Id : null);
        var audit = store.Record(db, actor, action, booking.Id, request.Mutation.CorrelationId, before,
            new { booking.Status, booking.PaidAmount, booking.CompletedAt, loyalty.Customer.TotalPoints,
                loyalty.Customer.MembershipTierId, PaymentId = payment?.Id, ReceivedAt = payment?.PaymentTime,
                PointId = point?.Id, PointDelta = loyalty.Delta, request.Reason, OperatorVerified = request.Evidence?.OperatorVerified,
                BackdateReason = request.Evidence?.BackdateReason }, now: accepted);
        scope.Attach(audit, receipt);
        await db.SaveChangesAsync(ct);
        return Result<BookingLifecycleResult>.Ok(Project(booking, reserved, payment, isReplay: false) with
        {
            Settlement = Facts(operation, receipt, point),
            Loyalty = loyalty.Summary(booking.CompletedAt)
        });
    }

    private static async Task<Result<BookingLifecycleResult>> ReplaySettlementAsync(AppDbContext db, User actor, Booking booking,
        ReceiptScope scope, StoredReceipt stored, CancellationToken ct, bool statusOnly)
    {
        SettlementReceipt? receipt;
        try
        {
            receipt = stored.ResultJson is { Length: > 0 and <= 256 } json ? JsonSerializer.Deserialize<SettlementReceipt>(json) : null;
        }
        catch (JsonException)
        {
            return Result<BookingLifecycleResult>.Fail(OutcomeUnknown);
        }
        if (stored.UserId != actor.Id || stored.Outcome != AuditOutcome.Succeeded || stored.EntityType != "Booking" ||
            receipt is not { BookingId: > 0 } || stored.EntityId != receipt.BookingId.ToString(CultureInfo.InvariantCulture))
            return Result<BookingLifecycleResult>.Fail(OutcomeUnknown);
        if (statusOnly && receipt.BookingId != booking.Id)
            return Result<BookingLifecycleResult>.Fail(ReceiptMissing);
        if (receipt.BookingId != booking.Id && (await LocationAsync(db, receipt.BookingId, ct) is not { } original ||
                                                !ManagementStore.InBranch(actor, original.BranchId)))
            return Result<BookingLifecycleResult>.Fail(Forbidden);
        if (!statusOnly && !string.Equals(stored.RequestHash, scope.Hash, StringComparison.Ordinal))
            return Result<BookingLifecycleResult>.Fail(Conflict);
        if (receipt.BookingId != booking.Id || receipt.CompletionTime is { } time && time != booking.CompletedAt ||
            scope.Operation == Adjust && (receipt.PaymentId is null || receipt.CompletionTime is not null || booking.CompletedAt is null) ||
            receipt.PaymentId is null && receipt.CompletionTime is null ||
            (receipt.PreviousTierId is null) != (receipt.AwardedTierId is null))
            return Result<BookingLifecycleResult>.Fail(OutcomeUnknown);

        var payment = receipt.PaymentId is not { } paymentId ? null : await db.Payments.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == paymentId && x.BookingId == booking.Id && x.CreatedByUserId == actor.Id && x.PaymentType == PaymentType.Final, ct);
        var point = receipt.PointId is not { } pointId ? null : await db.PointTransactions.AsNoTracking().SingleOrDefaultAsync(
            x => x.Id == pointId && x.BookingId == booking.Id && x.CustomerId == booking.CustomerId && x.CreatedByUserId == actor.Id, ct);
        if (receipt.PaymentId is not null && payment is null || receipt.PointId is not null && point is null ||
            point is not null && (scope.Operation == Adjust ? point.Kind != PointTransactionKind.Adjustment
                : point.Kind != PointTransactionKind.Award || receipt.CompletionTime is null))
            return Result<BookingLifecycleResult>.Fail(OutcomeUnknown);

        var summary = await (from customer in db.Customers.AsNoTracking()
                             join tier in db.MembershipTiers.AsNoTracking() on customer.MembershipTierId equals tier.Id
                             where customer.Id == booking.CustomerId
                             select new SettlementSummary(booking.CompletedAt, customer.TotalPoints, tier.Id, tier.Name)).SingleAsync(ct);
        var reserved = await ReservedAsync(db, booking.Id, ct);
        return Result<BookingLifecycleResult>.Ok(Project(booking, reserved, payment, isReplay: true) with
        {
            Settlement = Facts(Enum.Parse<SettlementOperation>(scope.Operation), receipt, point),
            Loyalty = summary
        });
    }

    private static SettlementFacts Facts(SettlementOperation operation, SettlementReceipt receipt, PointTransaction? point) =>
        new(operation, receipt.CompletionTime is not null, receipt.CompletionTime, point?.Id, point?.Points ?? 0,
            receipt.PreviousTierId, receipt.AwardedTierId);
}

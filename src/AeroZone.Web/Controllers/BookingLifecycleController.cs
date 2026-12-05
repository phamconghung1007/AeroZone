using System.Globalization;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Operations"), BookingJson]
public sealed class BookingLifecycleController(IBookingLifecycleService lifecycle) : ManagementController
{
    [HttpPost("/ops/bookings/{id:int}/payments"), EnableRateLimiting("booking-record-deposit")]
    public async Task<IActionResult> RecordDeposit(int id, [FromForm] DepositMutationInput input, CancellationToken ct)
    {
        if (!OnlyFields("rowVersion", "idempotencyKey", "amount", "paymentMethod", "bankBin", "accountNumber", "referenceCode",
                "operatorVerified", "actualReceivedAt", "backdateReason"))
            return Invalid();
        if (!TryPayment(input, out var amount, out var method, out var evidence, out var invalidField))
            return Invalid(invalidField);
        return ResponseFor(await lifecycle.RecordDepositAsync(Mutation(id, input), amount, method.GetValueOrDefault(), ct, evidence));
    }

    [HttpPost("/ops/bookings/{id:int}/complete"), EnableRateLimiting("booking-settlement")]
    public Task<IActionResult> Complete(int id, [FromForm] SettlementMutationInput input, CancellationToken ct) =>
        Settle(id, input, SettlementOperation.CompleteBooking, ct);

    [HttpPost("/ops/bookings/{id:int}/completed-adjustments"), EnableRateLimiting("booking-settlement")]
    public Task<IActionResult> Adjust(int id, [FromForm] SettlementMutationInput input, CancellationToken ct) =>
        Settle(id, input, SettlementOperation.AdjustCompletedPayment, ct);

    private async Task<IActionResult> Settle(int id, SettlementMutationInput input, SettlementOperation operation, CancellationToken ct)
    {
        if (!OnlyFields("rowVersion", "idempotencyKey", "amount", "paymentMethod", "bankBin", "accountNumber", "referenceCode",
                "operatorVerified", "actualReceivedAt", "backdateReason", "reason"))
            return Invalid();
        if (!TryPayment(input, out var amount, out var method, out var evidence, out var invalidField, allowAbsentAmount: true))
            return Invalid(invalidField);
        return ResponseFor(await lifecycle.SettleAsync(new(Mutation(id, input), amount, method, evidence, input.Reason), operation, ct));
    }

    private static bool TryPayment(DepositMutationInput input, out decimal amount, out PaymentMethod? method,
        out DepositEvidence? evidence, out string invalidField, bool allowAbsentAmount = false)
    {
        amount = 0;
        evidence = null;
        invalidField = "amount";
        method = input.PaymentMethod switch
        {
            nameof(PaymentMethod.Cash) => PaymentMethod.Cash,
            nameof(PaymentMethod.BankTransfer) => PaymentMethod.BankTransfer,
            null when allowAbsentAmount => null,
            _ => (PaymentMethod)0
        };
        if (!(allowAbsentAmount && input.Amount is null) &&
            (input.Amount is not { Length: >= 1 and <= 18 } amountText || amountText.Any(c => c is < '0' or > '9') ||
             !decimal.TryParse(amountText, NumberStyles.None, CultureInfo.InvariantCulture, out amount)))
            return false;
        DateTimeOffset? receivedAt = null;
        invalidField = "actualReceivedAt";
        if (!string.IsNullOrEmpty(input.ActualReceivedAt))
        {
            if (!DateTimeOffset.TryParseExact(input.ActualReceivedAt, "yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsed))
                return false;
            receivedAt = parsed;
        }
        evidence = new DepositEvidence(input.OperatorVerified, input.BankBin, input.AccountNumber, input.ReferenceCode,
            receivedAt, input.BackdateReason);
        return true;
    }

    [HttpPost("/ops/bookings/{id:int}/check-in"), EnableRateLimiting("booking-check-in")]
    public async Task<IActionResult> CheckIn(int id, [FromForm] LifecycleMutationInput input, CancellationToken ct)
    {
        if (!OnlyFields("rowVersion", "idempotencyKey"))
            return Invalid();
        var result = await lifecycle.CheckInAsync(Mutation(id, input), ct);
        return ResponseFor(result);
    }

    [HttpPost("/ops/bookings/{id:int}/payments/receipt"), EnableRateLimiting("booking-deposit-status")]
    public async Task<IActionResult> DepositReceipt(int id, [FromForm] string? idempotencyKey, CancellationToken ct)
    {
        if (!OnlyFields("idempotencyKey"))
            return Invalid("idempotencyKey");
        var result = await lifecycle.RecoverDepositAsync(id, idempotencyKey ?? "", ct);
        if (result.Error?.Code == "PAY_RECEIPT_MISSING")
            return new JsonResult(new { outcome = "missing" });
        return ResponseFor(result, audited: false);
    }

    [HttpPost("/ops/bookings/{id:int}/settlement/receipt"), EnableRateLimiting("booking-settlement-status")]
    public async Task<IActionResult> SettlementReceipt(int id, [FromForm] string? idempotencyKey, [FromForm] string? operation,
        CancellationToken ct)
    {
        if (!OnlyFields("idempotencyKey", "operation") ||
            operation is not (nameof(SettlementOperation.CompleteBooking) or nameof(SettlementOperation.AdjustCompletedPayment)))
            return Invalid("operation");
        var result = await lifecycle.RecoverSettlementAsync(id, idempotencyKey ?? "", Enum.Parse<SettlementOperation>(operation), ct);
        return result.Error?.Code == "PAY_RECEIPT_MISSING"
            ? new JsonResult(new { outcome = "missing" }) : ResponseFor(result, audited: false);
    }

    private BookingMutation Mutation(int id, LifecycleMutationInput input) =>
        new(id, input.RowVersion ?? "", input.IdempotencyKey ?? "", Correlation);

    private IActionResult ResponseFor(Result<BookingLifecycleResult> result, bool audited = true)
    {
        if (audited)
            HttpContext.Items[BookingJsonAttribute.AuditedByService] = true;
        if (!result.IsSuccess)
        {
            int? status = result.Error.Code switch
            {
                "BKG_NOT_FOUND" => StatusCodes.Status404NotFound,
                "BKG_STALE" or "BKG_INVALID_STATE" or "PAY_INVALID_STATE" or "PAY_LEDGER_INCONSISTENT" or "PAY_DUPLICATE_TRANSFER"
                    or "LOY_LEDGER_INCONSISTENT" =>
                    StatusCodes.Status409Conflict,
                _ => null
            };
            return BookingJsonAttribute.Problem(HttpContext, result.Error, status);
        }

        var response = result.Data!;
        return new JsonResult(new
        {
            response.BookingId, response.BookingCode, Status = response.Status.ToString(), response.RowVersion,
            FinalAmount = Money(response.Balance.FinalAmount), DepositAmount = Money(response.Balance.DepositAmount),
            PaidAmount = Money(response.Balance.PaidAmount), ReservedRefund = Money(response.Balance.ReservedRefund),
            NetPaid = Money(response.Balance.NetPaid), RemainingDeposit = Money(response.Balance.RemainingDeposit),
            MaximumCollectible = Money(response.Balance.MaximumCollectible), response.CheckedInAt, response.IsReplay,
            RemainingSettlement = Money(response.Balance.RemainingSettlement), response.Loyalty,
            Settlement = response.Settlement is not { } facts ? null : new
            {
                Operation = facts.Operation.ToString(), facts.CompletedByRequest, facts.CompletionTime,
                facts.PointTransactionId, facts.PointDelta, facts.PreviousTierId, facts.AwardedTierId
            },
            Payment = response.Payment is not { } payment ? null : new
            {
                payment.Id, Amount = Money(payment.Amount), Method = payment.Method.ToString(), payment.ReceivedAt
            }
        }) { StatusCode = response.Payment is not null && !response.IsReplay ? 201 : 200 };
    }

    private IActionResult Invalid(string? field = null) =>
        BookingJsonAttribute.Problem(HttpContext, new("VAL_FORMAT", "Kiểm tra lại dữ liệu yêu cầu.", field));

    internal static string Money(decimal value) => value.ToString("0", CultureInfo.InvariantCulture);
}

public class LifecycleMutationInput
{
    public string? RowVersion { get; init; }
    public string? IdempotencyKey { get; init; }
}

public class DepositMutationInput : LifecycleMutationInput
{
    public string? Amount { get; init; }
    public string? PaymentMethod { get; init; }
    public bool OperatorVerified { get; init; }
    public string? BankBin { get; init; }
    public string? AccountNumber { get; init; }
    public string? ReferenceCode { get; init; }
    public string? ActualReceivedAt { get; init; }
    public string? BackdateReason { get; init; }
}

public sealed class SettlementMutationInput : DepositMutationInput
{
    public string? Reason { get; init; }
}

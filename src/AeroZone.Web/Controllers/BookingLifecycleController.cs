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
        if (input.Amount is not { Length: >= 1 and <= 18 } amountText || amountText.Any(c => c is < '0' or > '9') ||
            !decimal.TryParse(amountText, NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
            return Invalid("amount");
        var method = input.PaymentMethod switch
        {
            nameof(PaymentMethod.Cash) => PaymentMethod.Cash,
            nameof(PaymentMethod.BankTransfer) => PaymentMethod.BankTransfer,
            _ => (PaymentMethod)0
        };
        DateTimeOffset? receivedAt = null;
        if (!string.IsNullOrEmpty(input.ActualReceivedAt))
        {
            if (!DateTimeOffset.TryParseExact(input.ActualReceivedAt, "yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsed))
                return Invalid("actualReceivedAt");
            receivedAt = parsed;
        }
        var evidence = new DepositEvidence(input.OperatorVerified, input.BankBin, input.AccountNumber, input.ReferenceCode,
            receivedAt, input.BackdateReason);
        var result = await lifecycle.RecordDepositAsync(Mutation(id, input), amount, method, ct, evidence);
        return ResponseFor(result);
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
                "BKG_STALE" or "BKG_INVALID_STATE" or "PAY_INVALID_STATE" or "PAY_LEDGER_INCONSISTENT" or "PAY_DUPLICATE_TRANSFER" =>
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

public sealed class DepositMutationInput : LifecycleMutationInput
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

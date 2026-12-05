using System.Globalization;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

[Authorize, BookingJson]
public sealed class BookingReversalsController(IBookingReversalService reversals) : FinancialController
{
    [HttpGet("/ops/bookings/{id:int}/cancel"), Authorize(Policy = "Operations"), EnableRateLimiting("booking-preview")]
    public Task<IActionResult> OperationsPreview(int id, CancellationToken ct) => Preview(id, BookingChannel.Counter, ct);

    [HttpGet("/portal/bookings/{id:int}/cancel"), Authorize(Policy = "Customer"), EnableRateLimiting("booking-preview")]
    public Task<IActionResult> PortalPreview(int id, CancellationToken ct) => Preview(id, BookingChannel.Online, ct);

    [HttpPost("/ops/bookings/{id:int}/cancel"), Authorize(Policy = "Operations"), EnableRateLimiting("booking-settlement")]
    public Task<IActionResult> OperationsCancel(int id, [FromForm] CancelForm form, CancellationToken ct) =>
        Cancel(id, BookingChannel.Counter, form, ct);

    [HttpPost("/portal/bookings/{id:int}/cancel"), Authorize(Policy = "Customer"), EnableRateLimiting("booking-settlement")]
    public Task<IActionResult> PortalCancel(int id, [FromForm] CancelForm form, CancellationToken ct) =>
        Cancel(id, BookingChannel.Online, form, ct);

    [HttpPost("/ops/bookings/{id:int}/cancel/receipt"), Authorize(Policy = "Operations"), EnableRateLimiting("booking-settlement-status")]
    public Task<IActionResult> OperationsCancelReceipt(int id, [FromForm] string? idempotencyKey, CancellationToken ct) =>
        CancellationReceipt(id, BookingChannel.Counter, idempotencyKey, ct);

    [HttpPost("/portal/bookings/{id:int}/cancel/receipt"), Authorize(Policy = "Customer"), EnableRateLimiting("booking-settlement-status")]
    public Task<IActionResult> PortalCancelReceipt(int id, [FromForm] string? idempotencyKey, CancellationToken ct) =>
        CancellationReceipt(id, BookingChannel.Online, idempotencyKey, ct);

    [HttpGet("/ops/refunds"), Authorize(Policy = "Operations"), EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> Index([FromQuery] RefundListFilterForm filter, CancellationToken ct)
    {
        if (!ModelState.IsValid || filter.Status is { } status && !Enum.IsDefined(status))
            return InvalidFinancial();
        var query = new RefundListFilter(filter.Status, filter.BranchId, filter.From, filter.Through, filter.Page);
        var result = await reversals.ListAsync(query, ct);
        return result.Data is { } page ? View("~/Views/Refunds/Index.cshtml", new RefundListPage(page, query)) : FinancialError(result.Error!);
    }

    [HttpGet("/ops/refunds/{id:int}"), Authorize(Policy = "Operations"), EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> Detail(int id, CancellationToken ct)
    {
        var result = await reversals.DetailAsync(id, ct);
        return result.Data is { } row ? View("~/Views/Refunds/Detail.cshtml", row) : FinancialError(result.Error!);
    }

    [HttpGet("/ops/bookings/{id:int}/refunds/request"), Authorize(Policy = "Operations"), EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> RequestPage(int id, CancellationToken ct)
    {
        var result = await reversals.PreviewAsync(id, BookingChannel.Counter, ct);
        if (result.Data?.Status == BookingStatus.Completed && User.IsInRole(nameof(Role.Staff)))
            return FinancialError(new("BKG_FORBIDDEN", "Bạn không có quyền điều chỉnh đơn đã hoàn tất."));
        return result.Data is { } preview ? View("~/Views/Refunds/Request.cshtml", preview) : FinancialError(result.Error!);
    }

    [HttpPost("/ops/bookings/{id:int}/refunds/request"), Authorize(Policy = "Operations"), EnableRateLimiting("booking-settlement")]
    public Task<IActionResult> RequestBooking(int id, [FromForm] RequestRefundForm form, CancellationToken ct) =>
        RequestRefund(new(id, null), form, ct);

    [HttpPost("/ops/bank-transactions/{id:long}/refunds/request"), Authorize(Policy = "ManagerUp"), EnableRateLimiting("booking-settlement")]
    public Task<IActionResult> RequestBank(long id, [FromForm] RequestRefundForm form, CancellationToken ct) =>
        RequestRefund(new(null, id), form, ct);

    [HttpPost("/ops/bookings/{id:int}/refunds/request/receipt"), Authorize(Policy = "Operations"), EnableRateLimiting("booking-settlement-status")]
    public Task<IActionResult> RequestBookingReceipt(int id, [FromForm] string? idempotencyKey, CancellationToken ct) =>
        Recover("RequestRefund", id, null, null, BookingChannel.Counter, idempotencyKey, ct);

    [HttpPost("/ops/bank-transactions/{id:long}/refunds/request/receipt"), Authorize(Policy = "ManagerUp"), EnableRateLimiting("booking-settlement-status")]
    public Task<IActionResult> RequestBankReceipt(long id, [FromForm] string? idempotencyKey, CancellationToken ct) =>
        Recover("RequestRefund", null, id, null, BookingChannel.Counter, idempotencyKey, ct);

    [HttpPost("/ops/refunds/{id:int}/approve"), Authorize(Policy = "ManagerUp"), EnableRateLimiting("booking-settlement")]
    public Task<IActionResult> Approve(int id, [FromForm] FinancialMutationForm form, CancellationToken ct) =>
        OnlyFields("rowVersion", "idempotencyKey") ? Process(id, RefundStatus.Approved, form, null, null, ct)
            : Task.FromResult(InvalidFinancial());

    [HttpPost("/ops/refunds/{id:int}/reject"), Authorize(Policy = "ManagerUp"), EnableRateLimiting("booking-settlement")]
    public Task<IActionResult> Reject(int id, [FromForm] RequestRefundForm form, CancellationToken ct) =>
        OnlyFields("rowVersion", "idempotencyKey", "reason", "correction") && !string.IsNullOrWhiteSpace(form.Reason) &&
        form.Correction is "Erroneous" or "Duplicate"
            ? Process(id, RefundStatus.Rejected, form, form.Reason, null, ct, Enum.Parse<RefundRejection>(form.Correction))
            : Task.FromResult(InvalidFinancial());

    [HttpPost("/ops/refunds/{id:int}/settle"), Authorize(Policy = "ManagerUp"), EnableRateLimiting("booking-settlement")]
    public Task<IActionResult> Settle(int id, [FromForm] SettleRefundForm form, CancellationToken ct)
    {
        if (!OnlyFields("rowVersion", "idempotencyKey", "reason", "method", "reference", "senderBin", "senderAccount", "confirmedPaid", "actualPaidAt") ||
            form.Method is not (nameof(PaymentMethod.Cash) or nameof(PaymentMethod.BankTransfer)))
            return Task.FromResult(InvalidFinancial());
        DateTimeOffset? actualPaidAt = null;
        if (!string.IsNullOrEmpty(form.ActualPaidAt))
        {
            if (!DateTime.TryParseExact(form.ActualPaidAt, ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) || local < DateTime.MinValue.AddHours(7))
                return Task.FromResult(InvalidFinancial());
            actualPaidAt = new DateTimeOffset(local, TimeSpan.FromHours(7));
        }
        return Process(id, RefundStatus.Completed, form, form.Reason, new(Enum.Parse<PaymentMethod>(form.Method),
            form.Reference ?? "", form.ConfirmedPaid, form.SenderBin, form.SenderAccount, actualPaidAt), ct);
    }

    [HttpPost("/ops/refunds/{id:int}/{actionName:regex(^(approve|reject|settle)$)}/receipt"),
        Authorize(Policy = "ManagerUp"), EnableRateLimiting("booking-settlement-status")]
    public Task<IActionResult> ProcessReceipt(int id, string actionName, [FromForm] string? idempotencyKey, CancellationToken ct)
    {
        var operation = actionName.ToLowerInvariant() switch
        {
            "approve" => "ApproveRefund",
            "reject" => "RejectRefund",
            _ => "SettleRefund"
        };
        return Recover(operation, null, null, id, BookingChannel.Counter, idempotencyKey, ct);
    }

    private async Task<IActionResult> Preview(int id, BookingChannel channel, CancellationToken ct)
    {
        var result = await reversals.PreviewAsync(id, channel, ct);
        if (result.Data is not { } value)
            return FinancialError(result.Error!);
        return Request.Headers.Accept.Any(x => x?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true)
            ? Json(new
            {
                value.BookingId, value.BookingCode, value.RowVersion, value.Start, value.FreeUntil, value.Eligible,
                Paid = value.Amounts.Paid.ToString("0", CultureInfo.InvariantCulture),
                Reserved = value.Amounts.Reserved.ToString("0", CultureInfo.InvariantCulture),
                Retention = value.Amounts.PolicyRetention.ToString("0", CultureInfo.InvariantCulture),
                NewRefund = value.Amounts.NewRefund.ToString("0", CultureInfo.InvariantCulture),
                Remaining = value.Amounts.RemainingAfterObligations.ToString("0", CultureInfo.InvariantCulture)
            }) : View("~/Views/Refunds/Cancel.cshtml", new CancelPage(value, channel == BookingChannel.Online));
    }

    private async Task<IActionResult> Cancel(int id, BookingChannel channel, CancelForm form, CancellationToken ct)
    {
        if (!OnlyFields("rowVersion", "idempotencyKey", "reason", "paid", "reserved", "retention", "newRefund") ||
            !Money(form.Paid, out var paid) || !Money(form.Reserved, out var reserved) ||
            !Money(form.Retention, out var retention) || !Money(form.NewRefund, out var refund))
            return InvalidFinancial();
        return FinancialResult(await reversals.CancelAsync(Mutation(id, form), channel, form.Reason, ct,
            new(paid, reserved, retention, refund)));
    }

    private Task<IActionResult> CancellationReceipt(int id, BookingChannel channel, string? key, CancellationToken ct) =>
        Recover("CancelBooking", id, null, null, channel, key, ct);

    private async Task<IActionResult> RequestRefund(RefundSource source, RequestRefundForm form, CancellationToken ct)
    {
        if (!OnlyFields("rowVersion", "idempotencyKey", "reason", "amount", "correctionReference", "evidenceVerified") ||
            !Money(form.Amount, out var amount))
            return InvalidFinancial();
        return FinancialResult(await reversals.RequestRefundAsync(new(source, amount, form.Reason ?? "",
            form.RowVersion ?? "", form.IdempotencyKey ?? "", Correlation, form.CorrectionReference, form.EvidenceVerified), ct));
    }

    private async Task<IActionResult> Process(int id, RefundStatus target, FinancialMutationForm form, string? reason,
        PayoutEvidence? payout, CancellationToken ct, RefundRejection? rejection = null) => FinancialResult(await reversals.ProcessRefundAsync(
        new(id, target, form.RowVersion ?? "", form.IdempotencyKey ?? "", Correlation, reason, payout, rejection), ct));

    private async Task<IActionResult> Recover(string operation, int? booking, long? bank, int? refund, BookingChannel channel,
        string? key, CancellationToken ct) => OnlyFields("idempotencyKey")
        ? FinancialResult(await reversals.RecoverAsync(operation, booking, bank, refund, channel, key ?? "", ct))
        : InvalidFinancial();

}

public abstract class FinancialController : ManagementController
{
    protected IActionResult FinancialResult(Result<ReversalResult> result) => result.Data is { } data
        ? Json(data) : FinancialError(result.Error!);

    protected IActionResult InvalidFinancial() => FinancialError(new("VAL_FORMAT", "Kiểm tra lại dữ liệu biểu mẫu."));

    protected IActionResult FinancialError(Error error)
    {
        if (error.Code is "BKG_COMMIT_UNKNOWN" or "PAY_RECEIPT_MISSING")
            HttpContext.Items[BookingJsonAttribute.AuditedByService] = true;
        return BookingJsonAttribute.Problem(HttpContext, error, error.Code switch
        {
            "BKG_NOT_FOUND" or "PAY_RECEIPT_MISSING" => 404,
            "BKG_STALE" or "BKG_INVALID_STATE" or "PAY_REFERENCE_DUPLICATE" or "PAY_LEDGER_INCONSISTENT" or "LOY_LEDGER_INCONSISTENT" => 409,
            _ => null
        });
    }

    protected BookingMutation Mutation(int id, FinancialMutationForm form) =>
        new(id, form.RowVersion ?? "", form.IdempotencyKey ?? "", Correlation);

    protected static bool Money(string? text, out decimal value)
    {
        value = 0;
        return text is { Length: > 0 and <= 18 } && text.All(char.IsAsciiDigit) &&
               decimal.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}

public class FinancialMutationForm
{
    public string? RowVersion { get; init; }
    public string? IdempotencyKey { get; init; }
}

public sealed class CancelForm : FinancialMutationForm
{
    public string? Reason { get; init; }
    public string? Paid { get; init; }
    public string? Reserved { get; init; }
    public string? Retention { get; init; }
    public string? NewRefund { get; init; }
}

public sealed class RequestRefundForm : FinancialMutationForm
{
    public string? Reason { get; init; }
    public string? Amount { get; init; }
    public string? Correction { get; init; }
    public string? CorrectionReference { get; init; }
    public bool EvidenceVerified { get; init; }
}

public sealed class SettleRefundForm : FinancialMutationForm
{
    public string? Reason { get; init; }
    public string? Method { get; init; }
    public string? Reference { get; init; }
    public string? SenderBin { get; init; }
    public string? SenderAccount { get; init; }
    public bool ConfirmedPaid { get; init; }
    public string? ActualPaidAt { get; init; }
}

public sealed class RefundListFilterForm
{
    public RefundStatus? Status { get; init; }
    public int? BranchId { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? Through { get; init; }
    public int Page { get; init; } = 1;
}

public sealed record RefundListPage(RefundPage Data, RefundListFilter Filter);
public sealed record CancelPage(CancellationPreview Preview, bool Portal);

public static class RefundText
{
    public static string Status(RefundStatus status) => status switch
    {
        RefundStatus.Pending => "Chờ duyệt",
        RefundStatus.Approved => "Đã duyệt",
        RefundStatus.Completed => "Đã hoàn",
        RefundStatus.Rejected => "Từ chối",
        _ => "—"
    };
}

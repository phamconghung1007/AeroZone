using AeroZone.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Operations"), BookingJson]
public sealed class InvoicesController(IInvoiceService invoices) : FinancialController
{
    [HttpGet("/ops/invoices/{id:int}"), EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> Preview(int id, [FromQuery] InvoiceFormat format = InvoiceFormat.A5, CancellationToken ct = default)
    {
        if (!ModelState.IsValid)
            return InvalidFinancial();
        var result = await invoices.PreviewInvoiceAsync(id, format, ct);
        return result.Data is { } invoice ? View(invoice) : FinancialError(result.Error!);
    }

    [HttpPost("/ops/invoices/{id:int}/print"), EnableRateLimiting("booking-settlement")]
    public async Task<IActionResult> Print(int id, [FromForm] InvoicePrintForm form, CancellationToken ct)
    {
        if (!OnlyFields("rowVersion", "idempotencyKey", "format", "previewReserved") || !Money(form.PreviewReserved, out var reserved))
            return InvalidFinancial();
        return FinancialResult(await invoices.PrintAsync(Mutation(id, form), form.Format, reserved, ct));
    }

    [HttpPost("/ops/invoices/{id:int}/print/receipt"), EnableRateLimiting("booking-settlement-status")]
    public async Task<IActionResult> Receipt(int id, [FromForm] string? idempotencyKey, CancellationToken ct) =>
        OnlyFields("idempotencyKey") ? FinancialResult(await invoices.RecoverPrintAsync(id, idempotencyKey ?? "", ct)) : InvalidFinancial();
}

public sealed class InvoicePrintForm : FinancialMutationForm
{
    public InvoiceFormat Format { get; init; }
    public string? PreviewReserved { get; init; }
}

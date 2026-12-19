using Microsoft.AspNetCore.Mvc;
using QRCoder;

namespace AeroZone.Web.Controllers;

public sealed partial class PortalController
{
    [HttpGet("/portal/bookings/{id:int}")]
    public Task<IActionResult> BookingResult(int id, CancellationToken ct) => RenderBookingResult(id, ct);

    [HttpGet("/portal/bookings/{id:int}/qr.png")]
    public async Task<IActionResult> BookingQr(int id, CancellationToken ct)
    {
        var result = await booking.ReadOnlineBookingResultAsync(id, ct);
        if (result.Error?.Code == "BKG_COMMIT_UNKNOWN") return StatusCode(503);
        if (result.Data is not { CanShowQr: true, Recipient: { } recipient, PayRef: { } reference } page ||
            VietQrPayload.Create(recipient.Bin, recipient.AccountNumber, page.RemainingDeposit, reference) is not { } payload)
            return Missing();

        using var code = QRCodeGenerator.GenerateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        using var renderer = new PngByteQRCode(code);
        return File(renderer.GetGraphic(7), "image/png");
    }

    private async Task<IActionResult> RenderBookingResult(int id, CancellationToken ct)
    {
        var result = await booking.ReadOnlineBookingResultAsync(id, ct);
        if (result.Error?.Code == "BKG_COMMIT_UNKNOWN") return StatusCode(503);
        return result.Data is { } page ? View("Receipt", page) : Missing();
    }
}

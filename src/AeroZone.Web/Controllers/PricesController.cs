using AeroZone.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroZone.Web.Controllers;

[AllowAnonymous]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PricesController(ICurrentPrices prices) : Controller
{
    [HttpGet("/prices")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var result = await prices.ReadAsync(ct);
        if (!result.IsSuccess)
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return View(result.Data);
    }
}

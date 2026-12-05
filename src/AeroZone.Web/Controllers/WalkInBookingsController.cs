using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Operations"), BookingJson, AutoValidateAntiforgeryToken]
public sealed class WalkInBookingsController(IWalkInService walkIn) : ManagementController
{
    private static readonly string[] SlotFields = ["courtId", "confirmedStart", "end", "customerId", "lookupProof"];
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    [HttpGet("/ops/bookings/walk-in/availability"), EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> Availability(int branchId, int durationMinutes, CancellationToken ct) =>
        ModelState.IsValid ? Respond(await walkIn.ReadWalkInAsync(branchId, durationMinutes, ct)) : Invalid();

    [HttpPost("/ops/bookings/walk-in/preview"), EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> Preview([FromForm] WalkInForm input, CancellationToken ct)
    {
        if (!OnlyFields(SlotFields) || !input.TryRead(out var slot, out var customer))
            return Invalid();
        var result = await walkIn.PreviewWalkInAsync(slot, customer, ct);
        return result.Data is { } preview ? new JsonResult(new
        {
            preview.Court, preview.Quote.Interval.Start, preview.Quote.Interval.End,
            preview.Quote.OriginalAmount, preview.Quote.DiscountPercent, preview.Quote.FinalAmount, preview.Quote.DepositAmount
        }, JsonOptions) : BookingJsonAttribute.Problem(HttpContext, result.Error!);
    }

    [HttpPost("/ops/bookings/walk-in"), EnableRateLimiting("booking-create")]
    public async Task<IActionResult> Create([FromForm] WalkInForm input, CancellationToken ct)
    {
        if (!OnlyFields([.. SlotFields, "name", "phone", "notes", "requestKey"]) || !input.TryRead(out var slot, out var customer))
            return Invalid();
        var result = await walkIn.CreateWalkInAsync(slot, customer, new(input.Name, input.Phone, input.Notes),
            input.RequestKey ?? "", Correlation, ct);
        HttpContext.Items[BookingJsonAttribute.AuditedByService] = true;
        return Respond(result, result.Data is { IsReplay: false } ? 201 : 200);
    }

    [HttpGet("/ops/bookings/walk-in/receipt"), EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> Receipt([FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Respond(await walkIn.RecoverWalkInAsync(key ?? "", ct));

    private IActionResult Respond<T>(Result<T> result, int status = 200) => result.IsSuccess
        ? new JsonResult(result.Data, JsonOptions) { StatusCode = status }
        : BookingJsonAttribute.Problem(HttpContext, result.Error!);

    private IActionResult Invalid() => BookingJsonAttribute.Problem(HttpContext, CounterSlotInput.Invalid());
}

public sealed class WalkInForm
{
    public int CourtId { get; init; }
    public string? ConfirmedStart { get; init; }
    public string? End { get; init; }
    public int? CustomerId { get; init; }
    public Guid? LookupProof { get; init; }
    public string? Name { get; init; }
    public string? Phone { get; init; }
    public string? Notes { get; init; }
    public string? RequestKey { get; init; }

    internal bool TryRead(out WalkInSlot slot, out CounterCustomerSelection? customer)
    {
        slot = null!;
        customer = null;
        if (CourtId <= 0 || CustomerId is <= 0 || CustomerId is null && LookupProof.HasValue ||
            !LocalTime(ConfirmedStart, out var start) || !LocalTime(End, out var end))
            return false;
        slot = new(CourtId, end, start);
        customer = CustomerId is int id ? new(id, LookupProof) : null;
        return true;
    }

    private static bool LocalTime(string? value, out DateTime time) =>
        DateTime.TryParseExact(value, ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"], CultureInfo.InvariantCulture,
            DateTimeStyles.None, out time);
}

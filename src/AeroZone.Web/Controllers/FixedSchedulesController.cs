using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Operations"), AutoValidateAntiforgeryToken]
[Route("/ops/fixed-schedules")]
public sealed class FixedSchedulesController(IFixedScheduleService fixedSchedules) : ManagementController
{
    private static readonly string[] CreateFields =
        ["courtId", "weekday", "startTime", "endTime", "startDate", "customerId", "lookupProof", "name", "phone", "notes"];

    [HttpGet, EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> Index(int page = 1, CancellationToken ct = default)
    {
        var result = await fixedSchedules.ListAsync(ModelState.IsValid ? page : 0, ct);
        if (result.Data is not { } rows)
            return FixedProblem(result.Error!);
        var courts = await fixedSchedules.CourtsAsync(ct);
        return courts.Data is { } choices
            ? View("~/Views/Management/FixedSchedules.cshtml", new FixedSchedulesPage(rows, choices))
            : FixedProblem(courts.Error!);
    }

    [HttpGet("{id:int}"), EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> Detail(int id, CancellationToken ct)
    {
        var result = await fixedSchedules.DetailAsync(id, ct);
        return result.Data is { } data ? View("~/Views/Management/FixedScheduleDetail.cshtml", data) : FixedProblem(result.Error!);
    }

    [HttpGet("{id:int}/preview-cancel"), BookingJson, EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> PreviewCancel(int id, CancellationToken ct) => Respond(await fixedSchedules.DetailAsync(id, ct));

    [HttpPost("preview"), BookingJson, EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> Preview([FromForm] FixedScheduleForm form, CancellationToken ct) =>
        OnlyFields(CreateFields) && form.TryRead(out var input)
            ? Respond(await fixedSchedules.PreviewAsync(input, ct)) : Invalid();

    [HttpPost, BookingJson, EnableRateLimiting("booking-create")]
    public async Task<IActionResult> Create([FromForm] FixedScheduleForm form, CancellationToken ct) =>
        OnlyFields([.. CreateFields, "requestKey"]) && form.TryRead(out var input)
            ? Respond(await fixedSchedules.CreateAsync(input, form.RequestKey ?? "", Correlation, ct), created: true) : Invalid();

    [HttpPost("{id:int}/cancel"), BookingJson, EnableRateLimiting("booking-settlement")]
    public async Task<IActionResult> Cancel(int id, [FromForm] string? rowVersion, [FromForm] string? confirmation,
        [FromForm] string? reason, [FromForm] string? requestKey, CancellationToken ct) =>
        OnlyFields("rowVersion", "confirmation", "reason", "requestKey")
            ? Respond(await fixedSchedules.CancelAsync(id, rowVersion ?? "", confirmation ?? "", reason ?? "",
                requestKey ?? "", Correlation, ct)) : Invalid();

    [HttpGet("receipt"), BookingJson, EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> CreationReceipt([FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Respond(await fixedSchedules.RecoverCreationAsync(key ?? "", ct));

    [HttpGet("{id:int}/cancel-receipt"), BookingJson, EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> CancellationReceipt(int id, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Respond(await fixedSchedules.RecoverCancellationAsync(id, key ?? "", ct));

    private IActionResult Respond<T>(Result<T> result, bool created = false) => result.IsSuccess
        ? new JsonResult(result.Data, WalkInBookingsController.JsonOptions) { StatusCode = created && result.Data is FixedCreated { IsReplay: false } ? 201 : 200 }
        : BookingJsonAttribute.Problem(HttpContext, result.Error!);

    private IActionResult FixedProblem(Error error) => ProblemPage(new Error(error.Code switch
    {
        "BKG_FORBIDDEN" => "MANAGE_FORBIDDEN",
        "BKG_NOT_FOUND" => "MANAGE_NOT_FOUND",
        _ => "MANAGE_INVALID"
    }, error.Message, error.Field));

    private IActionResult Invalid() => BookingJsonAttribute.Problem(HttpContext, CounterSlotInput.Invalid());
}

public sealed record FixedSchedulesPage(FixedSchedulePage Data, IReadOnlyList<BookingCourt> Courts);

public sealed class FixedScheduleForm
{
    public int CourtId { get; init; }
    public int? Weekday { get; init; }
    public string? StartTime { get; init; }
    public string? EndTime { get; init; }
    public string? StartDate { get; init; }
    public int CustomerId { get; init; }
    public Guid? LookupProof { get; init; }
    public string? Name { get; init; }
    public string? Phone { get; init; }
    public string? Notes { get; init; }
    public string? RequestKey { get; init; }

    internal bool TryRead(out FixedScheduleInput input)
    {
        input = null!;
        if (CourtId <= 0 || CustomerId <= 0 || Weekday is not (>= 0 and <= 6) ||
            !CounterBookingsController.LocalDate(StartDate, out var date) ||
            !Minute(StartTime, out var start) || !Minute(EndTime, out var end))
            return false;
        input = new(new(CourtId, (DayOfWeek)Weekday.Value, start, end, date), new(CustomerId, LookupProof), new(Name, Phone, Notes));
        return true;
    }

    private static bool Minute(string? text, out int minute)
    {
        minute = 1440;
        if (text == "24:00")
            return true;
        if (!TimeOnly.TryParseExact(text, "HH:mm", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var time))
            return false;
        minute = time.Hour * 60 + time.Minute;
        return true;
    }
}

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Web.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Operations"), BookingJson]
public sealed class CounterBookingsController(IAvailabilityService availability, IBookingService booking,
    ICustomerOperations customers, AccountFlowCookies flows) : ManagementController
{
    private static readonly string[] SlotFields = ["courtId", "date", "start", "end", "customerId", "lookupProof"];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    [HttpGet("/ops/bookings/new"), EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> New(int branchId, int court, string? date, int? slot, CancellationToken ct)
    {
        if (!ModelState.IsValid || !LocalDate(date, out var day) || slot is null)
            return Invalid();
        var result = await availability.ReadCounterFormAsync(branchId, court, day, slot.Value, ct);
        return result.IsSuccess ? PartialView("~/Views/Management/_CounterBookingForm.cshtml", result.Data) : Failure(result.Error!);
    }

    [HttpGet("/api/customers/search"), EnableRateLimiting("booking-search")]
    public async Task<IActionResult> Search(string? q, CancellationToken ct)
    {
        if (!ModelState.IsValid || q?.Trim().Length is not (>= 2 and <= 100))
            return Invalid("customerId");
        return ResponseFor(await customers.SearchForBookingAsync(q, ct));
    }

    [HttpPost("/api/customers/exact-phone"), EnableRateLimiting("customer-lookup")]
    public async Task<IActionResult> ExactPhone([FromForm] string? phone, CancellationToken ct)
    {
        if (!OnlyFields("phone"))
            return Invalid("phone");
        if (!flows.Allow("customer-lookup", flows.Browser(HttpContext), AuthenticationSetup.Owner(HttpContext)))
            return Failure(new("CUSTOMER_LOOKUP_LIMIT", "Đã hết lượt tra cứu trong phút này."));
        var result = await customers.LookupAsync(phone, Correlation, ct);
        HttpContext.Items[BookingJsonAttribute.AuditedByService] = true;
        return ResponseFor(result);
    }

    [HttpPost("/api/customers/quick-add"), EnableRateLimiting("booking-quick-add")]
    public async Task<IActionResult> QuickAdd([FromForm] int branchId, [FromForm] string? name, [FromForm] string? phone,
        CancellationToken ct)
    {
        if (!OnlyFields("branchId", "name", "phone") || branchId <= 0)
            return Invalid();
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
            return Invalid("name");
        if (LoginIdentifier.Parse(phone).Phone is not { } normalized)
            return Invalid("phone");
        var result = await customers.SaveAsync(null, new(name, null, normalized, branchId, true), null, Correlation, ct);
        HttpContext.Items[BookingJsonAttribute.AuditedByService] = true;
        if (result.Error?.Code == "MANAGE_DUPLICATE")
            return Failure(new("CUS_PHONE_DUP", "Số điện thoại đã có hồ sơ. Hãy tìm và chọn khách đã có.", "phone"));
        return result.IsSuccess
            ? new JsonResult(new BookingCustomerChoice(result.Data, name.Trim(), normalized)) { StatusCode = 201 }
            : Failure(result.Error!);
    }

    [HttpPost("/api/pricing/preview"), EnableRateLimiting("booking-preview")]
    public async Task<IActionResult> Preview([FromForm] CounterSlotInput input, CancellationToken ct)
    {
        if (!OnlyFields(SlotFields))
            return Invalid();
        if (input.Validate(out var slot, out var selection) is { } error)
            return Failure(error);
        var result = await booking.PreviewCounterAsync(slot!, selection!, ct);
        if (!result.IsSuccess)
            return Failure(result.Error!);
        var quote = result.Data!.Quote;
        return new JsonResult(new
        {
            result.Data.Court, quote.Interval.Start, quote.Interval.End, quote.Interval.DurationMinutes,
            quote.DayType, quote.Blocks, quote.OriginalAmount, quote.DiscountPercent,
            DiscountAmount = quote.OriginalAmount - quote.FinalAmount, quote.FinalAmount,
            quote.DepositPercentSnapshot, quote.DepositAmount
        }, JsonOptions);
    }

    [HttpPost("/ops/bookings"), EnableRateLimiting("booking-create")]
    public async Task<IActionResult> Create([FromForm] CounterCreateInput input, CancellationToken ct)
    {
        if (!OnlyFields([.. SlotFields, "name", "phone", "notes", "requestKey"]))
            return Invalid();
        if (input.Validate(out var slot, out var selection) is { } error)
            return Failure(error);
        if (!BookingRequest.IsValidKey(input.RequestKey))
            return Invalid("requestKey");
        if (input.Name?.Trim().Length > 100)
            return Invalid("name");
        if (input.Notes?.Trim().Length > 500)
            return Invalid("notes");
        var result = await booking.CreateCounterAsync(slot!, selection!, new(input.Name, input.Phone, input.Notes),
            input.RequestKey!, Correlation, ct);
        HttpContext.Items[BookingJsonAttribute.AuditedByService] = true;
        if (!result.IsSuccess)
            return Failure(result.Error!);
        var created = result.Data!;
        var quote = created.Snapshot.Quote;
        return new JsonResult(new
        {
            created.Id, created.Code, created.Status, created.IsReplay, created.Snapshot.Court,
            quote.Times.Start, quote.Times.End, quote.OriginalAmount, quote.DiscountPercent, quote.FinalAmount, quote.DepositAmount
        }, JsonOptions) { StatusCode = created.IsReplay ? 200 : 201 };
    }

    internal static bool LocalDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) &&
        date != DateOnly.MaxValue;

    private IActionResult ResponseFor<T>(Result<T> result) =>
        result.IsSuccess ? new JsonResult(result.Data, JsonOptions) : Failure(result.Error!);

    private IActionResult Invalid(string? field = null) => Failure(CounterSlotInput.Invalid(field));

    private IActionResult Failure(Error error) => BookingJsonAttribute.Problem(HttpContext, error);
}

public class CounterSlotInput
{
    public int CourtId { get; init; }
    public int CustomerId { get; init; }
    public string? Date { get; init; }
    public string? Start { get; init; }
    public string? End { get; init; }
    public Guid? LookupProof { get; init; }

    internal Error? Validate(out BookingSlot? slot, out CounterCustomerSelection? customer)
    {
        slot = null;
        customer = null;
        if (CourtId <= 0) return Invalid("courtId");
        if (CustomerId <= 0) return Invalid("customerId");
        if (!CounterBookingsController.LocalDate(Date, out var date)) return Invalid("date");
        if (!TimeOnly.TryParseExact(Start, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
            return Invalid("start");
        DateTime end;
        if (End == "24:00") end = date.AddDays(1).ToDateTime(TimeOnly.MinValue);
        else if (TimeOnly.TryParseExact(End, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            end = date.ToDateTime(time);
        else return Invalid("end");
        slot = new(CourtId, new(date.ToDateTime(start), end));
        customer = new(CustomerId, LookupProof);
        return null;
    }

    internal static Error Invalid(string? field = null) => new("VAL_FORMAT", "Kiểm tra lại dữ liệu đặt sân.", field);
}

public sealed class CounterCreateInput : CounterSlotInput
{
    public string? Name { get; init; }
    public string? Phone { get; init; }
    public string? Notes { get; init; }
    public string? RequestKey { get; init; }
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
internal sealed class BookingJsonAttribute : Attribute, IAlwaysRunResultFilter
{
    internal static readonly object AuditedByService = new();

    internal static ObjectResult Problem(HttpContext http, Error error, int? statusOverride = null)
    {
        var status = statusOverride ?? error.Code switch
        {
            "AUTH_REQUIRED" => 401,
            "BKG_FORBIDDEN" or "MANAGE_FORBIDDEN" => 403,
            "BKG_COURT_NOT_FOUND" or "BKG_NOT_FOUND" or "MANAGE_NOT_FOUND" => 404,
            "BKG_OVERLAP" or "BKG_CONCURRENCY" or "BKG_COMMIT_UNKNOWN" or "IDEMPOTENCY_CONFLICT" or
                "CUS_PHONE_DUP" or "CUS_CONTACT_DUP" or "MANAGE_CONFLICT" or "BKG_STALE" or "BKG_WALKIN_CHANGED" or
                "FIX_DUPLICATE" or "FIX_ALL_CONFLICT" or "FIX_INACTIVE" => 409,
            "BKG_RATE_LIMIT" or "CUSTOMER_LOOKUP_LIMIT" => 429,
            "BKG_UNEXPECTED" or "BKG_INVALID_STATE" => 500,
            _ => 422
        };
        if (status == 429 && !http.Response.Headers.ContainsKey("Retry-After"))
            http.Response.Headers.RetryAfter = "60";
        return new ObjectResult(Body(http, status, error))
        {
            StatusCode = status, ContentTypes = { "application/problem+json" }
        };
    }

    private static ProblemDetails Body(HttpContext http, int status, Error error)
    {
        var problem = new ProblemDetails
        {
            Status = status, Title = "Không thể thực hiện yêu cầu đặt sân", Detail = error.Message,
            Type = $"urn:aerozone:error:{error.Code}",
            Extensions = { ["code"] = error.Code, ["traceId"] = AuthenticationSetup.Correlation(http).ToString("N") }
        };
        var field = error.Field ?? (error.Code is "BKG_GAP_30" or "BKG_OVERLAP" or "BKG_OUTSIDE_HOURS" or
            "BKG_INVALID_MINUTE" or "BKG_DURATION_MIN" or "BKG_DURATION_MAX" ? "end" : null);
        if (field is not null) problem.Extensions["field"] = field;
        return problem;
    }

    internal static Task RejectAsync(HttpContext http, int status, Error error) =>
        Results.Json(Body(http, status, error), statusCode: status, contentType: "application/problem+json").ExecuteAsync(http);

    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is AntiforgeryValidationFailedResult)
            context.Result = Problem(context.HttpContext, new("VAL_CSRF", "Phiên biểu mẫu không hợp lệ. Hãy mở lại biểu mẫu."));
    }

    public void OnResultExecuted(ResultExecutedContext context) { }

    internal static Task RejectUnexpectedAsync(HttpContext context, Exception error)
    {
        context.RequestServices.GetRequiredService<ILogger<CounterBookingsController>>()
            .LogError("Counter booking request failed with {FailureType}. Correlation {CorrelationId}",
                error.GetType().Name, AuthenticationSetup.Correlation(context));
        context.Response.ContentLength = null;
        return RejectAsync(context, 500, new("BKG_UNEXPECTED", "Chưa thể xác nhận kết quả yêu cầu."));
    }
}

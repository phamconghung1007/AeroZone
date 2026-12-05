using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Web.Identity;
using AeroZone.Web.Resources;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Operations")]
public sealed class ScheduleController(IScheduleService schedule, IClock clock) : ManagementController
{
    private static readonly JsonSerializerOptions ScheduleJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    [HttpGet("/ops/schedule")]
    public async Task<IActionResult> Index([FromQuery] int? branchId, [FromQuery] DateOnly? date, CancellationToken ct)
    {
        var result = await schedule.ListBranchesAsync(ct);
        if (!result.IsSuccess)
        {
            Response.StatusCode = Status(result.Error);
            return View("~/Views/Management/Problem.cshtml", ScheduleText.Detail(result.Error));
        }

        if (!ModelState.IsValid || date == DateOnly.MaxValue || branchId is <= 0)
            return BadRequest();
        var access = result.Data!;
        if (branchId is int selected && !access.Branches.Any(branch => branch.Id == selected))
            return Forbid();
        var today = DateOnly.FromDateTime(clock.Now.ToOffset(TimeSpan.FromHours(7)).DateTime);
        return View("~/Views/Management/Schedule.cshtml", new OperationsSchedulePage(access, date ?? today, today, branchId));
    }

    [ScheduleJson, HttpGet("/api/schedule")]
    public async Task<IActionResult> Read([FromQuery] int? branchId, [FromQuery] string? date, CancellationToken ct)
    {
        if (!ModelState.IsValid || branchId is not > 0)
            return Failure(new("VAL_FORMAT", ScheduleText.Get("InvalidBranch"), "branchId"));
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ||
            parsed == DateOnly.MaxValue)
            return Failure(new("VAL_FORMAT", ScheduleText.Get("InvalidDate"), "date"));

        var result = await schedule.ReadAsync(branchId.Value, parsed, ct);
        return result.IsSuccess ? new JsonResult(result.Data, ScheduleJsonOptions) : Failure(result.Error);
    }

    [ScheduleJson, HttpGet("/ops/bookings/{id:int}/panel")]
    public async Task<IActionResult> Panel(int id, CancellationToken ct)
    {
        if (id <= 0)
            return Failure(new("VAL_FORMAT", ScheduleText.Get("InvalidBooking"), "id"));
        var result = await schedule.ReadBookingAsync(id, ct);
        if (!result.IsSuccess)
            return Failure(result.Error);
        var detail = result.Data!;
        var action = detail.Actions;
        return new JsonResult(new
        {
            detail.Id, detail.Code, detail.Branch, detail.Court, detail.Start, detail.End, detail.Type, detail.Channel,
            detail.Status, detail.Customer, detail.Phone, detail.Original, detail.Discount, detail.Final, detail.Deposit,
            detail.Paid, detail.ReservedRefund, detail.DepositDeadline,
            Actions = new
            {
                action.RowVersion, action.ServerNow, action.CheckedInAt, action.NoShowGraceMinutes, action.CanRecordDeposit,
                action.CanRecordBankTransfer, action.CanCheckIn, action.DepositExpired, action.HasOlderPayments,
                action.CompletedAt, action.CanCollectFinal, action.CanCompleteWithoutPayment, action.CanTransferFinal,
                action.CompletedUnderpaid, action.BookingPoints,
                CanAdjustCompleted = action.CompletedUnderpaid && (User.IsInRole("Admin") || User.IsInRole("Manager")),
                CanBackdate = User.IsInRole("Admin") || User.IsInRole("Manager"),
                Original = BookingLifecycleController.Money(detail.Original), Final = BookingLifecycleController.Money(detail.Final),
                Deposit = BookingLifecycleController.Money(detail.Deposit), Paid = BookingLifecycleController.Money(detail.Paid),
                ReservedRefund = BookingLifecycleController.Money(detail.ReservedRefund),
                RecentPayments = action.RecentPayments.Select(x => new { x.Id, x.Type, x.Method,
                    Amount = BookingLifecycleController.Money(x.Amount), x.ReceivedAt })
            }
        }, ScheduleJsonOptions);
    }

    private ObjectResult Failure(Error error)
    {
        var status = Status(error);
        return new ObjectResult(ScheduleJsonAttribute.Body(HttpContext, status, error))
        {
            StatusCode = status,
            ContentTypes = { "application/problem+json" }
        };
    }

    private static int Status(Error error) => error.Code switch
    {
        "BKG_FORBIDDEN" => StatusCodes.Status403Forbidden,
        "VAL_FORMAT" => StatusCodes.Status422UnprocessableEntity,
        "SCHEDULE_NOT_FOUND" => StatusCodes.Status404NotFound,
        "SCHEDULE_UNAVAILABLE" => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status409Conflict
    };
}

public sealed record OperationsSchedulePage(ScheduleBranchList Access, DateOnly Date, DateOnly Today, int? BranchId);

[AttributeUsage(AttributeTargets.Method)]
internal sealed class ScheduleJsonAttribute : Attribute
{
    internal static ProblemDetails Body(HttpContext context, int status, Error error)
    {
        var problem = new ProblemDetails
        {
            Type = $"urn:aerozone:error:{error.Code}",
            Title = ScheduleText.Get("ReadError"),
            Status = status,
            Detail = ScheduleText.Detail(error),
            Extensions = { ["code"] = error.Code, ["traceId"] = AuthenticationSetup.Correlation(context).ToString("N") }
        };
        if (error.Field is not null)
            problem.Extensions["field"] = error.Field;
        return problem;
    }

    internal static Task RejectAsync(HttpContext context, int status)
    {
        var error = status == StatusCodes.Status401Unauthorized
            ? new Error("AUTH_REQUIRED", ScheduleText.Get("LoginRequired"))
            : new Error("BKG_FORBIDDEN", ScheduleText.Get("ScopeDenied"));
        return Results.Json(Body(context, status, error), statusCode: status, contentType: "application/problem+json")
            .ExecuteAsync(context);
    }
}

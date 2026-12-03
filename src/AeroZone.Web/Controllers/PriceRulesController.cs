using System.Globalization;
using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Admin"), Route("manage/price-rules")]
public sealed class PriceRulesController(IPriceRuleAdministration prices) : ManagementController
{
    private static readonly string[] RowFields = ["rowDayType", "startMinute", "endMinute", "pricePerHour"];

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] string day = "Weekday", CancellationToken ct = default)
    {
        if (!PriceCoverageValidator.TryDay(day, out var selected))
            return InvalidForm();
        var result = await prices.LoadAsync(selected, ct);
        if (!result.IsSuccess)
            return ProblemPage(result.Error);
        var rules = result.Data!.Bands.Select(PriceCoverageValidator.Draft).ToArray();
        return Editor(selected, result.Data.Version, rules);
    }

    [HttpPost, RequestFormLimits(ValueCountLimit = 150, ValueLengthLimit = 1024)]
    public async Task<IActionResult> Save(CancellationToken ct)
    {
        if (!Request.HasFormContentType)
            return InvalidForm();
        var form = await Request.ReadFormAsync(ct);
        if (form.Keys.Any(key => !RowFields.Contains(key, StringComparer.OrdinalIgnoreCase) &&
            key is not ("day" or "version" or "__RequestVerificationToken")) ||
            form["day"].Count != 1 || form["version"].Count != 1 || form["__RequestVerificationToken"].Count != 1 ||
            !PriceCoverageValidator.TryDay(form["day"][0], out var day))
            return InvalidForm();
        var count = form["startMinute"].Count;
        if (count > PriceCoverageValidator.MaxRows || RowFields.Any(field => form[field].Count != count))
            return InvalidForm();
        var rules = Enumerable.Range(0, count).Select(i => new PriceDraftRow(form["rowDayType"][i] ?? "",
            form["startMinute"][i] ?? "", form["endMinute"][i] ?? "", form["pricePerHour"][i] ?? "")).ToArray();
        var version = form["version"].ToString();
        var result = await prices.ReplaceAsync(day, version, rules, Correlation, ct);
        if (result.IsSuccess)
            return Completed(result, $"/manage/price-rules?day={day}");

        Response.StatusCode = result.Error.Code switch
        {
            "MANAGE_FORBIDDEN" => StatusCodes.Status403Forbidden,
            "VAL_FORMAT" or "VAL_REQUIRED" or "MANAGE_INVALID" => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status409Conflict
        };
        return Editor(day, version, rules, result.Error.Message);
    }

    private ViewResult Editor(DayType day, string version, IReadOnlyList<PriceDraftRow> rows, string? error = null) =>
        View("Index", new PriceEditor(day, version, rows, PriceCoverageValidator.CheckCoverage(day.ToString(), rows), error));
}

public sealed record PriceEditor(DayType Day, string Version, IReadOnlyList<PriceDraftRow> Rows, PriceCoverage Coverage, string? Error)
{
    public static string Time(int minute) => string.Create(CultureInfo.InvariantCulture, $"{minute / 60:00}:{minute % 60:00}");
}

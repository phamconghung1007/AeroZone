using System.Security.Cryptography;
using System.Text.Json;
using AeroZone.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

public sealed record PortalSearch(IReadOnlyList<BranchChoice> Branches, DateOnly Today, PortalDraft? Previous);
public sealed record PortalInterval(int BranchId, int CourtId, string Date, int? First, int? Last);

[Authorize(Policy = "Customer")]
public sealed class PortalController(IAvailabilityService availability, IBookingService booking,
    PortalDrafts drafts, ICurrentUser current, IClock clock) : ManagementController
{
    [HttpGet("/portal/search")]
    public async Task<IActionResult> Search(string? draft, CancellationToken ct)
    {
        var branches = await availability.ReadOnlineBranchesAsync(ct);
        if (!branches.IsSuccess) return Forbid();
        PortalDraft? previous = null;
        if (draft is not null)
        {
            previous = await ReadDraft(draft, ct);
            if (previous is null) return Missing();
        }
        return View(new PortalSearch(branches.Data!, DateOnly.FromDateTime(clock.Now.ToOffset(TimeSpan.FromHours(7)).DateTime), previous));
    }

    [BookingJson, HttpGet("/api/availability"), EnableRateLimiting("booking-search")]
    public async Task<IActionResult> Day(int branchId, string? date, CancellationToken ct)
    {
        if (!ModelState.IsValid || !CounterBookingsController.LocalDate(date, out var day)) return Invalid();
        var result = await availability.ReadOnlineAsync(new(branchId, day), ct);
        if (!result.IsSuccess) return BookingJsonAttribute.Problem(HttpContext, result.Error!);
        var data = result.Data!;
        return Json(new { courts = data.Courts.Select(row => new { row.Court.Id, row.Court.Name, type = row.Court.Type.ToString(),
            slots = row.Slots.Select(s => s.Occupied ? "occupied" : s.Start < data.EarliestOnlineStart ? "late" : "free") }) });
    }

    [BookingJson, HttpPost("/portal/pricing/preview"), EnableRateLimiting("booking-preview")]
    public Task<IActionResult> Preview([FromForm] PortalInterval input, CancellationToken ct) => Quote(input, false, null, ct);

    [BookingJson, HttpPost("/portal/booking/draft"), EnableRateLimiting("booking-create")]
    public Task<IActionResult> Next([FromForm] PortalInterval input, [FromForm] string? revision, CancellationToken ct) =>
        Quote(input, true, revision, ct);

    private async Task<IActionResult> Quote(PortalInterval input, bool issue, string? revision, CancellationToken ct)
    {
        string[] fields = ["branchId", "courtId", "date", "first", "last"];
        if (!OnlyFields(issue ? [.. fields, "revision"] : fields) || input.First is not int first ||
            input.Last is not int last || first < 0 || last >= 36 || first > last ||
            !CounterBookingsController.LocalDate(input.Date, out var date)) return Invalid();
        var opening = date.ToDateTime(new TimeOnly(6, 0));
        var slot = new BookingSlot(input.CourtId, new(opening.AddMinutes(30 * first), opening.AddMinutes(30 * (last + 1))));
        var result = await booking.PreviewOnlineAsync(slot, ct);
        if (!result.IsSuccess) return BookingJsonAttribute.Problem(HttpContext, result.Error!);
        var quote = PortalQuote.From(result.Data!);
        if (quote.BranchId != input.BranchId) return Invalid();
        var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(quote)));
        if (!issue) return Json(new { quote, revision = version });
        var owner = await Owner(ct);
        if (owner is null) return Forbid();
        if (revision != version) return BookingJsonAttribute.Problem(HttpContext,
            new("BKG_STALE", "Giá đã thay đổi. Vui lòng xem lại báo giá."));
        var draft = drafts.Issue(owner, quote);
        return draft is null ? BookingJsonAttribute.Problem(HttpContext, new("BKG_RATE_LIMIT", "Hãy thử lại sau."))
            : Json(new { url = Url.Action(nameof(Confirm), new { draft = draft.Id }) });
    }

    [HttpGet("/portal/booking/confirm")]
    public async Task<IActionResult> Confirm(string? draft, CancellationToken ct) =>
        await ReadDraft(draft, ct) is { } value ? View(value) : Missing();

    private async Task<DraftOwner?> Owner(CancellationToken ct)
    {
        var result = await availability.ReadCustomerIdAsync(ct);
        return result.IsSuccess && current.SessionBinding is { Length: > 0 } session && current.SecurityStamp is { Length: > 0 } stamp
            ? new(result.Data, session, stamp) : null;
    }

    private async Task<PortalDraft?> ReadDraft(string? draft, CancellationToken ct) =>
        await Owner(ct) is { } owner ? drafts.Read(draft, owner) : null;
    private IActionResult Missing() => NotFound("Bản nháp đã hết hạn hoặc không khả dụng.");
    private IActionResult Invalid() => BookingJsonAttribute.Problem(HttpContext, CounterSlotInput.Invalid());
}

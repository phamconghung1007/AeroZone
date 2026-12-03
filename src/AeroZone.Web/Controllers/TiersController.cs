using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Admin"), Route("manage/tiers")]
public sealed class TiersController(ITierAdministration tiers) : ManagementController
{
    private const string Path = "/manage/tiers";
    private static readonly SettingRule Discount = new("DiscountPercent", 0, 100, Decimal: true);

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var result = await tiers.ListAsync(ct);
        return result.IsSuccess ? View(result.Data) : ProblemPage(result.Error);
    }

    [HttpGet("create")]
    public IActionResult Create() => View("Edit", model: null);

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var result = await tiers.ListAsync(ct);
        if (!result.IsSuccess) return ProblemPage(result.Error);
        var row = result.Data!.SingleOrDefault(tier => tier.Id == id);
        return row is null ? ProblemPage(new Error("MANAGE_NOT_FOUND", "Không tìm thấy hạng.")) : View("Edit", row);
    }

    [HttpPost("create"), HttpPost("{id:int}")]
    public async Task<IActionResult> Save([FromRoute] int? id, [FromForm] string? name, [FromForm] int? minPoints,
        [FromForm] string? discountPercent, [FromForm] string? description, [FromForm] byte[]? version, CancellationToken ct)
    {
        if (!OnlyFields("name", "minPoints", "discountPercent", "description", "version") ||
            minPoints is null || !Discount.TryParse(discountPercent, out var discount))
            return InvalidForm();
        return Completed(await tiers.SaveAsync(id, new(name, minPoints.Value, discount, description), version, Correlation, ct), Path);
    }

    [HttpPost("{id:int}/delete")]
    public async Task<IActionResult> Delete(int id, [FromForm] byte[]? version, CancellationToken ct) =>
        OnlyFields("version") && version is { Length: 8 }
            ? Completed(await tiers.DeleteAsync(id, version, Correlation, ct), Path)
            : InvalidForm();
}

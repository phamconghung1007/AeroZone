using AeroZone.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Admin"), Route("manage/branches")]
public sealed class BranchesController(IBranchManagement branches) : ManagementController
{
    private const string ListPath = "/manage/branches";

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] ManagementFilter filter, CancellationToken ct)
    {
        if (!ModelState.IsValid) return InvalidForm();
        var result = await branches.ListAsync(filter, ct);
        return result.IsSuccess ? View(new ManagementList<BranchRow>(result.Data!, filter, ListPath)) : ProblemPage(result.Error);
    }

    [HttpGet("create")]
    public IActionResult Create() => View("Edit", (BranchRow?)null);

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var result = await branches.FindAsync(id, ct);
        return result.IsSuccess ? View(result.Data) : ProblemPage(result.Error);
    }

    [HttpPost("create"), HttpPost("{id:int}")]
    public async Task<IActionResult> Save([FromRoute] int? id, BranchInput input, byte[]? version, CancellationToken ct) =>
        ModelState.IsValid ? Completed(await branches.SaveAsync(id, input, version, Correlation, ct), ListPath) : InvalidForm();

    [HttpPost("{id:int}/status")]
    public async Task<IActionResult> SetActive([FromRoute] int id, bool active, byte[]? version, CancellationToken ct) =>
        ModelState.IsValid && version is not null ? Completed(await branches.SetActiveAsync(id, active, version, Correlation, ct),
            ListPath) : InvalidForm();

    [HttpPost("{id:int}/bank")]
    public async Task<IActionResult> SetBank([FromRoute] int id, BranchBankInput input, byte[]? version, CancellationToken ct) =>
        ModelState.IsValid && version is not null ? Completed(await branches.SetBankAsync(id, input, version, Correlation, ct),
            $"{ListPath}/{id}") : InvalidForm();
}

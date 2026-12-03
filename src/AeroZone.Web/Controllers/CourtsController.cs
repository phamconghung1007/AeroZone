using AeroZone.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "ManagerUp"), Route("manage/courts")]
public sealed class CourtsController(ICourtManagement courts) : ManagementController
{
    private const string ListPath = "/manage/courts";

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] ManagementFilter filter, CancellationToken ct)
    {
        if (!ModelState.IsValid) return InvalidForm();
        var result = await courts.ListAsync(filter, ct);
        return result.IsSuccess ? View(new ManagementList<CourtRow>(result.Data!, filter, ListPath)) : ProblemPage(result.Error);
    }

    [HttpGet("create")]
    public Task<IActionResult> Create(CancellationToken ct) => FormAsync(null, ct);

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var result = await courts.FindAsync(id, ct);
        return result.IsSuccess ? await FormAsync(result.Data, ct) : ProblemPage(result.Error);
    }

    [HttpPost("create"), HttpPost("{id:int}")]
    public async Task<IActionResult> Save([FromRoute] int? id, CourtInput input, byte[]? version, CancellationToken ct) =>
        ModelState.IsValid ? Completed(await courts.SaveAsync(id, input, version, Correlation, ct), ListPath) : InvalidForm();

    [HttpPost("{id:int}/status")]
    public async Task<IActionResult> SetActive([FromRoute] int id, bool active, byte[]? version, CancellationToken ct) =>
        ModelState.IsValid && version is not null ? Completed(await courts.SetActiveAsync(id, active, version, Correlation, ct),
            ListPath) : InvalidForm();

    private async Task<IActionResult> FormAsync(CourtRow? row, CancellationToken ct)
    {
        var result = await courts.ListAsync(new(), ct);
        return result.IsSuccess ? View("Edit", new CourtForm(row, result.Data!.Branches)) : ProblemPage(result.Error);
    }
}

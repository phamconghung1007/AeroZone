using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "ManagerUp"), Route("manage/users")]
public sealed class UsersController(IUserAdministration users) : ManagementController
{
    private const string ListPath = "/manage/users";

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] ManagementFilter filter, CancellationToken ct)
    {
        if (!ModelState.IsValid) return InvalidForm();
        var result = await users.ListAsync(filter, ct);
        return result.IsSuccess ? View(new ManagementList<UserRow>(result.Data!, filter, ListPath)) : ProblemPage(result.Error);
    }

    [HttpGet("create")]
    public Task<IActionResult> Create(CancellationToken ct) => FormAsync(null, ct);

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var result = await users.FindAsync(id, ct);
        return result.IsSuccess ? await FormAsync(result.Data, ct) : ProblemPage(result.Error);
    }

    [HttpPost("create")]
    public async Task<IActionResult> Create(UserInput input, Guid submission, CancellationToken ct) =>
        ModelState.IsValid ? Credential(await users.CreateAsync(input, submission, Correlation, ct)) : InvalidForm();

    [HttpPost("{id:int}")]
    public async Task<IActionResult> Save([FromRoute] int id, UserInput input, byte[]? version, CancellationToken ct) =>
        ModelState.IsValid && version is not null ? Completed(await users.EditAsync(id, input, version, Correlation, ct),
            ListPath) : InvalidForm();

    [HttpPost("{id:int}/status")]
    public async Task<IActionResult> SetActive([FromRoute] int id, bool active, byte[]? version, CancellationToken ct) =>
        ModelState.IsValid && version is not null ? Completed(await users.SetActiveAsync(id, active, version, Correlation, ct),
            ListPath) : InvalidForm();

    [HttpPost("{id:int}/reset")]
    public async Task<IActionResult> Reset([FromRoute] int id, byte[]? version, Guid submission, CancellationToken ct) =>
        ModelState.IsValid && version is not null ? Credential(await users.ResetAsync(id, version, submission, Correlation, ct))
            : InvalidForm();

    [Authorize(Policy = "Admin"), HttpPost("{id:int}/unlock")]
    public async Task<IActionResult> Unlock([FromRoute] int id, byte[]? version, CancellationToken ct) =>
        ModelState.IsValid && version is not null ? Completed(await users.UnlockAsync(id, version, Correlation, ct),
            ListPath) : InvalidForm();

    private IActionResult Credential(Result<TemporaryCredential> result) =>
        result.IsSuccess ? View("Credential", result.Data) : ProblemPage(result.Error);

    private async Task<IActionResult> FormAsync(UserRow? row, CancellationToken ct)
    {
        var result = await users.ListAsync(new(), ct);
        return result.IsSuccess ? View("Edit", new UserForm(row, result.Data!.Branches, Guid.NewGuid())) : ProblemPage(result.Error);
    }
}

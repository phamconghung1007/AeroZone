using AeroZone.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Admin"), Route("manage/audit-logs")]
public sealed class AuditLogsController(IAuditAdministration audit) : ManagementController
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] AuditFilter filter, CancellationToken ct)
    {
        if (!ModelState.IsValid) return InvalidForm();
        var result = await audit.ListAsync(filter, ct);
        return result.Data is { } page ? View("~/Views/Management/AuditLogs.cshtml", new AuditListPage(page, filter)) : ProblemPage(result.Error!);
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Detail(long id, CancellationToken ct)
    {
        var result = await audit.FindAsync(id, ct);
        return result.Data is { } detail ? View("~/Views/Management/AuditLogDetail.cshtml", detail) : ProblemPage(result.Error!);
    }
}

public sealed record AuditListPage(ManagementPage<AuditRow> Data, AuditFilter Filter);

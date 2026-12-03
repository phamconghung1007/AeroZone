using AeroZone.Application.Abstractions;
using AeroZone.Web.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Operations"), Route("ops/customers")]
public sealed class CustomersController(ICustomerOperations customers, AccountFlowCookies flows) : ManagementController
{
    private const string Path = "/ops/customers";

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] CustomerFilter filter, CancellationToken ct)
    {
        if (!ModelState.IsValid) return InvalidForm();
        var result = await customers.ListAsync(filter, ct);
        return result.IsSuccess ? View(new CustomerListPage(result.Data!, filter)) : ProblemPage(result.Error);
    }

    [HttpGet("create")]
    public async Task<IActionResult> Create(CancellationToken ct)
    {
        var result = await customers.ListAsync(new(), ct);
        return result.IsSuccess ? View("Edit", new CustomerEditor(null, result.Data!.Page.Branches)) : ProblemPage(result.Error);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var result = await customers.FindAsync(id, ct);
        return result.IsSuccess ? View("Edit", new CustomerEditor(result.Data, [])) : ProblemPage(result.Error);
    }

    [HttpPost("create"), HttpPost("{id:int}")]
    public async Task<IActionResult> Save([FromRoute] int? id, [FromForm] string? name, [FromForm] string? email,
        [FromForm] string? phone, [FromForm] int? originBranchId, [FromForm] byte[]? version, CancellationToken ct)
    {
        if (!OnlyFields("name", "email", "phone", "originBranchId", "version")) return InvalidForm();
        var input = new CounterCustomerInput(name, email, phone, originBranchId,
            Request.Form.ContainsKey("email") || Request.Form.ContainsKey("phone"));
        return Completed(await customers.SaveAsync(id, input, version, Correlation, ct), Path);
    }

    [HttpPost("lookup"), EnableRateLimiting("customer-lookup")]
    public async Task<IActionResult> Lookup([FromForm] string? phone, CancellationToken ct)
    {
        if (!OnlyFields("phone")) return InvalidForm();
        if (!flows.Allow("customer-lookup", flows.Browser(HttpContext), AuthenticationSetup.Owner(HttpContext)))
            return ProblemPage(new("CUSTOMER_LOOKUP_LIMIT", "Đã hết lượt tra cứu trong phút này. Hãy thử lại sau."));
        var result = await customers.LookupAsync(phone, Correlation, ct);
        return result.IsSuccess ? View(result.Data) : ProblemPage(result.Error);
    }

    [HttpPost("{id:int}/deactivate"), Authorize(Policy = "Admin")]
    public async Task<IActionResult> Deactivate(int id, [FromForm] byte[]? version, CancellationToken ct) =>
        OnlyFields("version") && version is { Length: 8 }
            ? Completed(await customers.DeactivateAsync(id, version, Correlation, ct), Path)
            : InvalidForm();
}

public sealed record CustomerListPage(CustomerList Data, CustomerFilter Filter);
public sealed record CustomerEditor(CustomerRow? Row, IReadOnlyList<BranchChoice> Branches);

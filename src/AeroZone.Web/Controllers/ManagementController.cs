using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Web.Identity;
using Microsoft.AspNetCore.Mvc;

namespace AeroZone.Web.Controllers;

[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(16_384), RequestFormLimits(ValueCountLimit = 32, ValueLengthLimit = 1024)]
public abstract class ManagementController : Controller
{
    protected Guid Correlation => AuthenticationSetup.Correlation(HttpContext);

    protected IActionResult ProblemPage(Error error)
    {
        Response.StatusCode = error.Code switch
        {
            "MANAGE_FORBIDDEN" => StatusCodes.Status403Forbidden,
            "MANAGE_NOT_FOUND" => StatusCodes.Status404NotFound,
            "MANAGE_INVALID" => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status409Conflict
        };
        return View("~/Views/Management/Problem.cshtml", error.Message);
    }

    protected IActionResult Completed(Result<int> result, string path)
    {
        if (!result.IsSuccess)
            return ProblemPage(result.Error);
        TempData["ManagementNotice"] = "Đã lưu thay đổi.";
        return LocalRedirect(path);
    }

    protected IActionResult InvalidForm() => ProblemPage(new Error("MANAGE_INVALID", "Kiểm tra lại dữ liệu biểu mẫu."));
}

public sealed record ManagementList<T>(ManagementPage<T> Data, ManagementFilter Filter, string Path);
public sealed record CourtForm(CourtRow? Row, IReadOnlyList<BranchChoice> Branches);
public sealed record UserForm(UserRow? Row, IReadOnlyList<BranchChoice> Branches, Guid Submission);

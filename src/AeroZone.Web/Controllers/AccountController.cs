using System.ComponentModel.DataAnnotations;
using AeroZone.Application.Abstractions;
using AeroZone.Web.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

public sealed class AccountController(
    IAccountAuthentication authentication, IAuthenticationSchemeProvider schemes, ICurrentUser currentUser) : Controller
{
    [AllowAnonymous, HttpGet("/account/login")]
    public async Task<IActionResult> Login(string? returnUrl, bool googleError = false)
    {
        var model = new LoginInput { ReturnUrl = AuthenticationSetup.SafeReturnUrl(returnUrl) };
        if (googleError)
            ModelState.AddModelError(string.Empty, "Không thể đăng nhập Google. Hãy dùng tài khoản đã liên kết hoặc liên hệ hỗ trợ.");
        return await LoginViewAsync(model);
    }

    [AllowAnonymous, HttpPost("/account/login"), EnableRateLimiting("login")]
    [RequestSizeLimit(8192), RequestFormLimits(ValueCountLimit = 12, ValueLengthLimit = 2048)]
    public async Task<IActionResult> Login(LoginInput input, CancellationToken cancellationToken)
    {
        input.ReturnUrl = AuthenticationSetup.SafeReturnUrl(input.ReturnUrl);
        if (!string.IsNullOrEmpty(input.Password) && !LoginIdentifier.IsSupportedPassword(input.Password))
            ModelState.AddModelError(nameof(input.Password), "Mật khẩu phải có tối đa 72 byte và dùng ký tự hợp lệ.");
        if (!ModelState.IsValid)
            return await LoginViewAsync(input);

        var result = await authentication.LoginAsync(input.Identifier, input.Password, AuthenticationSetup.Correlation(HttpContext), cancellationToken);
        if (!result.IsSuccess)
        {
            ModelState.AddModelError(string.Empty, result.Error!.Message);
            return await LoginViewAsync(input);
        }
        await AuthenticationSetup.SignInAsync(HttpContext, result.Data!, input.RememberMe);
        return LocalRedirect(AuthenticationSetup.Destination(result.Data!, input.ReturnUrl));
    }

    [AllowAnonymous, HttpPost("/account/google"), EnableRateLimiting("login")]
    [RequestSizeLimit(8192), RequestFormLimits(ValueCountLimit = 12, ValueLengthLimit = 2048)]
    public async Task<IActionResult> Google(string? returnUrl, bool rememberMe = false)
    {
        if (await schemes.GetSchemeAsync(AuthenticationSetup.Google) is null)
            return NotFound();
        var state = new AuthenticationProperties { RedirectUri = AuthenticationSetup.SafeReturnUrl(returnUrl) ?? "/portal/search" };
        state.Items[AuthenticationSetup.GoogleRemember] = rememberMe ? "1" : "0";
        return Challenge(state, AuthenticationSetup.Google);
    }

    [Authorize(Policy = AuthenticationSetup.SessionPolicy), HttpPost("/account/logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        try
        {
            await authentication.RecordLogoutAsync(currentUser.Identity!, AuthenticationSetup.Correlation(HttpContext), cancellationToken);
        }
        finally
        {
            await HttpContext.SignOutAsync(AuthenticationSetup.Cookie);
        }
        return LocalRedirect("/");
    }

    [Authorize(Policy = AuthenticationSetup.SessionPolicy), HttpGet("/account/password-required")]
    public IActionResult PasswordRequired() => View("SessionPage", "Tài khoản cần đổi mật khẩu. Vui lòng liên hệ quản trị viên.");

    [Authorize(Policy = "Operations"), HttpGet("/ops/schedule")]
    public IActionResult Schedule() => View("SessionPage", "Khu vực vận hành. Lịch sân sẽ có ở mốc triển khai sau.");

    [Authorize(Policy = "Customer"), HttpGet("/portal/search")]
    public IActionResult Portal() => View("SessionPage", "Khu vực khách hàng. Tìm sân sẽ có ở mốc triển khai sau.");

    [AllowAnonymous, HttpGet("/error/403")]
    public IActionResult Denied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Content("Bạn không có quyền truy cập trang này.", "text/plain; charset=utf-8");
    }

    private async Task<IActionResult> LoginViewAsync(LoginInput input)
    {
        input.Password = string.Empty;
        ViewData["GoogleEnabled"] = await schemes.GetSchemeAsync(AuthenticationSetup.Google) is not null;
        return View("Login", input);
    }
}

public sealed class LoginInput
{
    [Required(ErrorMessage = "Nhập tên đăng nhập, email hoặc số điện thoại.")]
    [StringLength(254, ErrorMessage = "Định danh quá dài.")]
    public string Identifier { get; set; } = string.Empty;

    [Required(ErrorMessage = "Nhập mật khẩu.")]
    [StringLength(72, ErrorMessage = "Mật khẩu quá dài.")]
    public string Password { get; set; } = string.Empty;

    public bool RememberMe { get; set; }
    public string? ReturnUrl { get; set; }
}

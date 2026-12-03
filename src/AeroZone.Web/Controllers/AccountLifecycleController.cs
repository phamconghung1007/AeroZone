using System.Diagnostics;
using System.Security.Cryptography;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Web.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

[RequestSizeLimit(8192), RequestFormLimits(ValueCountLimit = 12, ValueLengthLimit = 512)]
public sealed class AccountLifecycleController(IAccountLifecycle accounts, IVerificationService verification,
    AccountFlowCookies flows, TimeProvider clock, IAuthenticationSchemeProvider schemes) : Controller
{
    internal const string RegisterFlow = "register";
    internal const string RecoveryFlow = "recovery";
    internal const string GoogleFlow = "google-registration";
    internal const string PasswordFlow = "google-password";
    private const string RecoveryNotice = "Nếu thông tin phù hợp với tài khoản, mã xác minh sẽ được gửi.";
    private const string InvalidCode = "Mã xác minh không hợp lệ hoặc đã hết hạn.";
    private const string ReauthenticationFailed = "Không thể xác thực lại tài khoản.";

    [AllowAnonymous, HttpGet("/account/register")]
    public Task<IActionResult> Register() => ShowFlowAsync(RegisterFlow);

    [AllowAnonymous, HttpGet("/account/recovery")]
    public Task<IActionResult> Recovery() => ShowFlowAsync(RecoveryFlow);

    [AllowAnonymous, HttpPost("/account/register/send"), EnableRateLimiting("account-send")]
    public Task<IActionResult> SendRegistration(string? destination, string? action, CancellationToken ct) =>
        SendAsync(RegisterFlow, destination, action == "resend", ct);

    [AllowAnonymous, HttpPost("/account/recovery/send"), EnableRateLimiting("account-send")]
    public Task<IActionResult> SendRecovery(string? destination, string? action, CancellationToken ct) =>
        SendAsync(RecoveryFlow, destination, action == "resend", ct);

    [AllowAnonymous, HttpPost("/account/register"), EnableRateLimiting("registration")]
    public async Task<IActionResult> Register(AccountLifecycleInput input, CancellationToken ct)
    {
        var flow = ReadOtp(RegisterFlow);
        var google = ReadGoogle();
        if (!flows.Allow("verify", flows.Browser(HttpContext), null))
            return StatusCode(StatusCodes.Status429TooManyRequests);
        if (flow is not null && flow.Google != google)
            return await ShowFlowAsync(RegisterFlow, "Phiên xác thực Google đã thay đổi hoặc hết hạn.");
        if (flow is null && google?.TrustedEmail is null)
            return await ShowFlowAsync(RegisterFlow, InvalidCode);
        var result = await accounts.RegisterAsync(input.FullName ?? "", input.Password ?? "", input.Confirmation ?? "",
            flow?.Scope, input.Code ?? "", google, AuthenticationSetup.Correlation(HttpContext), ct);
        if (!result.IsSuccess)
            return await ShowFlowAsync(RegisterFlow, result.Error.Message);
        AccountFlowCookies.Clear(HttpContext, RegisterFlow);
        AccountFlowCookies.Clear(HttpContext, GoogleFlow);
        TempData["AccountNotice"] = "Đăng ký thành công. Hãy đăng nhập để tiếp tục.";
        return LocalRedirect("/account/login");
    }

    [AllowAnonymous, HttpPost("/account/recovery"), EnableRateLimiting("account-verify")]
    public async Task<IActionResult> Recovery(AccountLifecycleInput input, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var flow = ReadOtp(RecoveryFlow);
        var allowed = flows.Allow("verify", flows.Browser(HttpContext), flow?.Owner);
        if (!NewPasswordPolicy.Accepts(input.Password ?? "", input.Confirmation ?? ""))
            return await ShowFlowAsync(RecoveryFlow, "Mật khẩu cần ít nhất 8 ký tự, có chữ và số, tối đa 72 byte và phải khớp với xác nhận.");
        if (!allowed || flow?.Owner is not { } owner)
        {
            await PadRecoveryAsync(started, 950, ct);
            return await ShowFlowAsync(RecoveryFlow, InvalidCode);
        }
        var result = await accounts.ResetAsync(owner, flow.Scope, input.Code ?? "", input.Password ?? "",
            input.Confirmation ?? "", AuthenticationSetup.Correlation(HttpContext), ct);
        if (!result.IsSuccess)
        {
            await PadRecoveryAsync(started, 950, ct);
            return await ShowFlowAsync(RecoveryFlow, InvalidCode);
        }
        AccountFlowCookies.Clear(HttpContext, RecoveryFlow);
        await HttpContext.SignOutAsync(AuthenticationSetup.Cookie);
        TempData["AccountNotice"] = "Đã đặt lại mật khẩu. Hãy đăng nhập bằng mật khẩu mới.";
        return LocalRedirect("/account/login");
    }

    [AllowAnonymous, HttpPost("/account/register/google"), EnableRateLimiting("account-flow")]
    public async Task<IActionResult> RegisterGoogle()
    {
        if (await schemes.GetSchemeAsync(AuthenticationSetup.Google) is null)
            return NotFound();
        var state = new AuthenticationProperties { RedirectUri = "/account/register" };
        state.Items[AuthenticationSetup.GoogleMode] = "Register";
        state.Items[AuthenticationSetup.GoogleBrowser] = flows.Browser(HttpContext);
        return Challenge(state, AuthenticationSetup.Google);
    }

    [Authorize(Policy = AuthenticationSetup.SessionPolicy), HttpGet("/account/password-required"), HttpGet("/account/password")]
    public IActionResult Password() => PasswordPage();

    [Authorize(Policy = AuthenticationSetup.SessionPolicy), HttpPost("/account/password"), EnableRateLimiting("account-flow")]
    public async Task<IActionResult> Password(AccountLifecycleInput input, CancellationToken ct)
    {
        var owner = AuthenticationSetup.Owner(HttpContext)!;
        var proof = ReadPasswordProof(owner);
        var result = await accounts.ChangePasswordAsync(owner, input.CurrentPassword ?? "", input.Password ?? "",
            input.Confirmation ?? "", proof?.Subject, AuthenticationSetup.Correlation(HttpContext), ct);
        if (!result.IsSuccess)
            return PasswordPage(result.Error.Message);
        AccountFlowCookies.Clear(HttpContext, PasswordFlow);
        await HttpContext.SignOutAsync(AuthenticationSetup.Cookie);
        TempData["AccountNotice"] = "Đã đổi mật khẩu. Hãy đăng nhập lại để tiếp tục.";
        return LocalRedirect("/account/login");
    }

    [Authorize(Policy = "Customer"), HttpGet("/account/methods")]
    public async Task<IActionResult> Methods(CancellationToken ct)
    {
        var methods = await accounts.MethodsAsync(AuthenticationSetup.Owner(HttpContext)!, ct);
        return methods is null ? Forbid() : View("Methods", new AccountMethodsPage(methods.Value,
            await schemes.GetSchemeAsync(AuthenticationSetup.Google) is not null));
    }

    [Authorize(Policy = "Customer"), HttpPost("/account/methods/link"), EnableRateLimiting("account-flow")]
    public Task<IActionResult> Link(string? currentPassword, CancellationToken ct) =>
        StartGoogleProofAsync(GoogleAccountOperation.Link, currentPassword, ct);

    [Authorize(Policy = "Customer"), HttpPost("/account/methods/unlink"), EnableRateLimiting("account-flow")]
    public Task<IActionResult> Unlink(string? currentPassword, CancellationToken ct) =>
        StartGoogleProofAsync(GoogleAccountOperation.Unlink, currentPassword, ct);

    [Authorize(Policy = "Customer"), HttpPost("/account/methods/password"), EnableRateLimiting("account-flow")]
    public Task<IActionResult> GooglePassword(CancellationToken ct) =>
        StartGoogleProofAsync(GoogleAccountOperation.SetPassword, null, ct);

    private async Task<IActionResult> StartGoogleProofAsync(GoogleAccountOperation mode, string? current, CancellationToken ct)
    {
        if (await schemes.GetSchemeAsync(AuthenticationSetup.Google) is null)
            return NotFound();
        var owner = AuthenticationSetup.Owner(HttpContext)!;
        var methods = await accounts.MethodsAsync(owner, ct);
        var permitted = methods is { } available && (mode switch
        {
            GoogleAccountOperation.SetPassword => available.Google && !available.LocalPassword,
            GoogleAccountOperation.Link => available.LocalPassword && !available.Google,
            GoogleAccountOperation.Unlink => available.LocalPassword && available.Google,
            _ => false
        });
        if (!permitted || mode != GoogleAccountOperation.SetPassword &&
            !await accounts.ReauthenticateAsync(owner, current ?? "", ct))
        {
            TempData["AccountNotice"] = ReauthenticationFailed;
            return LocalRedirect("/account/methods");
        }
        var state = new AuthenticationProperties { RedirectUri = "/account/methods" };
        AuthenticationSetup.WriteGoogleState(state, mode, owner, flows.Browser(HttpContext), clock.GetUtcNow());
        return Challenge(state, AuthenticationSetup.Google);
    }

    private async Task<IActionResult> SendAsync(string name, string? destination, bool resend, CancellationToken ct)
    {
        var recovery = name == RecoveryFlow;
        var started = Stopwatch.GetTimestamp();
        var now = clock.GetUtcNow();
        var prior = ReadOtp(name);
        var browser = flows.Browser(HttpContext);
        var scope = VerificationScope.Create(null, destination ?? "",
            recovery ? VerificationPurpose.ResetPassword : VerificationPurpose.Register, browser, AccountFlowCookies.Nonce());
        if (prior is not null && scope?.Destination == prior.Scope.Destination)
            resend = true;
        AccountOtpFlow flow;
        if (resend)
        {
            if (prior is null || prior.RetryAt > now)
                return await ShowFlowAsync(name, recovery ? RecoveryNotice : "Vui lòng chờ trước khi gửi lại mã.");
            flow = prior;
        }
        else
        {
            if (scope is null)
                return await ShowFlowAsync(name, "Nhập email hoặc số điện thoại hợp lệ.");
            var owner = recovery ? await accounts.FindRecoveryOwnerAsync(scope, ct) : null;
            flow = new AccountOtpFlow(browser, scope with { UserId = owner?.Id, OwnerStamp = owner?.SecurityStamp }, owner,
                recovery ? null : ReadGoogle(), null, now);
        }

        var allowed = flows.Allow("send", browser, flow.Owner);
        if (!allowed && !recovery)
            return StatusCode(StatusCodes.Status429TooManyRequests);
        var sent = allowed && (!recovery || flow.Owner is not null) ? await verification.SendAsync(flow.Scope, ct) : null;
        if (recovery)
            await PadRecoveryAsync(started, 9000, ct);
        var delivery = sent is { IsSuccess: true } ? sent.Data : flow.Delivery;
        flow = flow with
        {
            Delivery = recovery ? new(now.AddMinutes(15), now.AddSeconds(30)) : delivery,
            RetryAt = recovery ? now.AddSeconds(30) : delivery is { } current && current.NextResendAt > now
                ? current.NextResendAt : now.AddSeconds(30)
        };
        flows.Write(HttpContext, name, flow, TimeSpan.FromHours(1));
        if (sent is { IsSuccess: false } && !recovery)
            TempData["AccountNotice"] = sent.Error.Message;
        return LocalRedirect(recovery ? "/account/recovery" : "/account/register");
    }

    private async Task<IActionResult> ShowFlowAsync(string name, string? error = null)
    {
        var flow = ReadOtp(name);
        var recovery = name == RecoveryFlow;
        var trusted = flow is null && !recovery ? ReadGoogle()?.TrustedEmail : null;
        var page = new AccountOtpPage(recovery, flow is not null, !recovery && ReadGoogle() is not null,
            flow is not null ? Mask(flow.Scope.Destination) : trusted is not null ? Mask(trusted) : null,
            flow?.Delivery?.ExpiresAt, flow?.RetryAt, recovery && flow is not null ? RecoveryNotice : null,
            !recovery && await schemes.GetSchemeAsync(AuthenticationSetup.Google) is not null, error,
            flow?.RetryAt > clock.GetUtcNow());
        return View("Verification", page);
    }

    private AccountOtpFlow? ReadOtp(string name)
    {
        var flow = flows.Read<AccountOtpFlow>(HttpContext, name);
        return flow is not null && flows.MatchesBrowser(HttpContext, flow.Browser) ? flow : null;
    }

    private GoogleRegistration? ReadGoogle()
    {
        var proof = flows.Read<AccountGoogleFlow>(HttpContext, GoogleFlow);
        return proof is not null && flows.MatchesBrowser(HttpContext, proof.Browser) ? proof.Google : null;
    }

    private GooglePasswordFlow? ReadPasswordProof(AccountOwner owner)
    {
        var proof = flows.Read<GooglePasswordFlow>(HttpContext, PasswordFlow);
        return proof is not null && proof.Owner == owner && flows.MatchesBrowser(HttpContext, proof.Browser) ? proof : null;
    }

    private IActionResult PasswordPage(string? error = null) =>
        View("Password", new AccountPasswordPage(ReadPasswordProof(AuthenticationSetup.Owner(HttpContext)!) is not null, error));

    private static string Mask(string value)
    {
        var separator = value.IndexOf('@');
        return separator > 0 ? value[..1] + "***" + value[separator..] : "******" + value[^4..];
    }

    private static Task PadRecoveryAsync(long started, int minimumMilliseconds, CancellationToken ct)
    {
        var remaining = TimeSpan.FromMilliseconds(minimumMilliseconds + RandomNumberGenerator.GetInt32(201)) -
            Stopwatch.GetElapsedTime(started);
        return remaining > TimeSpan.Zero ? Task.Delay(remaining, ct) : Task.CompletedTask;
    }
}

public sealed class AccountLifecycleInput
{
    public string? FullName { get; set; }
    public string? Code { get; set; }
    public string? CurrentPassword { get; set; }
    public string? Password { get; set; }
    public string? Confirmation { get; set; }
}

public sealed record AccountOtpPage(bool Recovery, bool Otp, bool Google, string? Masked, DateTimeOffset? ExpiresAt,
    DateTimeOffset? RetryAt, string? Notice, bool GoogleEnabled, string? Error, bool ResendDisabled);

public sealed record AccountMethodsPage(AccountMethods Methods, bool GoogleEnabled);
public sealed record AccountPasswordPage(bool GoogleProof, string? Error);

using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Domain;
using AeroZone.Web.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

[Authorize(Policy = "Customer"), Route("account/profile")]
public sealed class ProfileController(ICustomerProfile profiles, IAccountLifecycle accounts, AccountFlowCookies flows,
    IConfiguration configuration, TimeProvider clock) : ManagementController
{
    internal const string GoogleFlow = "profile-google";
    internal const string GoogleSessionKey = "aerozone:profile-session";
    private const string ContactFlow = "profile-contact";
    private const string Path = "/account/profile";
    private bool GoogleEnabled => configuration.GetValue<bool>("Authentication:Google:Enabled");
    private AccountOwner Owner => AuthenticationSetup.Owner(HttpContext)!;
    private string? Session => AuthenticationSetup.SessionBinding(User);

    [HttpGet, HttpGet("{id:int}")]
    public async Task<IActionResult> Index([FromRoute] int? id, [FromQuery(Name = "id")] int? queryId, CancellationToken ct)
    {
        if (!ModelState.IsValid) return InvalidForm();
        if (id.HasValue && queryId.HasValue && id != queryId)
            return ProblemPage(new Error("MANAGE_NOT_FOUND", "Không tìm thấy hồ sơ."));
        var profile = await profiles.GetAsync(id ?? queryId, ct);
        if (!profile.IsSuccess) return ProblemPage(profile.Error);
        var methods = await accounts.MethodsAsync(Owner, ct);
        if (methods is null) return Forbid();
        var contact = ReadContact();
        var delivery = contact?.Delivery;
        return View(new ProfilePage(profile.Data!, methods.Value, GoogleEnabled, GoogleProof() is not null,
            contact?.Proof.Scope.Channel, delivery));
    }

    [HttpPost("name")]
    public async Task<IActionResult> Rename([FromForm] string? name, [FromForm] byte[]? version, CancellationToken ct) =>
        OnlyFields("name", "version") && version is { Length: 8 } && Request.Query.Count == 0
            ? Completed(await profiles.RenameAsync(name, version, Correlation, ct), Path)
            : InvalidForm();

    [HttpPost("contact/google"), EnableRateLimiting("account-flow")]
    public async Task<IActionResult> Google(CancellationToken ct)
    {
        if (!OnlyFields() || !GoogleEnabled || Session is not { } session ||
            await accounts.MethodsAsync(Owner, ct) is not { LocalPassword: false, Google: true })
            return InvalidForm();
        var state = new AuthenticationProperties();
        state.Items[GoogleSessionKey] = session;
        AuthenticationSetup.WriteGoogleState(state, GoogleAccountOperation.Contact, Owner, flows.Browser(HttpContext), clock.GetUtcNow());
        return Challenge(state, AuthenticationSetup.Google);
    }

    [HttpPost("contact/send"), EnableRateLimiting("account-send")]
    public async Task<IActionResult> Send([FromForm] VerificationChannel channel, [FromForm] string? destination,
        [FromForm] string? password, [FromForm] byte[]? version, CancellationToken ct)
    {
        if (!OnlyFields("channel", "destination", "password", "version") || destination is null ||
            !Request.Form.ContainsKey("channel") || !Enum.IsDefined(channel) || version is not { Length: 8 } || Session is not { } session)
            return InvalidForm();
        var browser = flows.Browser(HttpContext);
        if (!flows.Allow("send", browser, Owner)) return TooMany();
        var profile = await profiles.GetAsync(null, ct);
        if (!profile.IsSuccess) return ProblemPage(profile.Error);
        var google = GoogleProof();
        var prepared = await accounts.PrepareContactAsync(Owner, profile.Data!.Id, version, channel, destination,
            browser, password ?? "", google?.TakeSubject(), ct);
        if (!prepared.IsSuccess) return ProblemPage(prepared.Error);
        var sent = await accounts.SendContactAsync(prepared.Data!, ct);
        if (!sent.IsSuccess) return ProblemPage(sent.Error);
        flows.ClearServerState(HttpContext, GoogleFlow);
        WriteContact(new(browser, session, prepared.Data!, sent.Data));
        return LocalRedirect(Path);
    }

    [HttpPost("contact/resend"), EnableRateLimiting("account-send")]
    public async Task<IActionResult> Resend(CancellationToken ct)
    {
        var contact = ReadContact();
        if (!OnlyFields() || contact is null) return InvalidForm();
        if (!flows.Allow("send", contact.Browser, Owner)) return TooMany();
        var sent = await accounts.SendContactAsync(contact.Proof, ct);
        if (!sent.IsSuccess) return ProblemPage(sent.Error);
        WriteContact(contact with { Delivery = sent.Data });
        return LocalRedirect(Path);
    }

    [HttpPost("contact/confirm"), EnableRateLimiting("account-verify")]
    public async Task<IActionResult> Confirm([FromForm] string? code, CancellationToken ct)
    {
        var contact = ReadContact();
        if (!OnlyFields("code") || contact is null || code is null) return InvalidForm();
        if (!flows.Allow("verify", contact.Browser, Owner)) return TooMany();
        var changed = await accounts.ChangeContactAsync(contact.Proof, code, Correlation, ct);
        if (!changed.IsSuccess) return ProblemPage(changed.Error);
        flows.ClearServerState(HttpContext, ContactFlow);
        flows.ClearServerState(HttpContext, GoogleFlow);
        await HttpContext.SignOutAsync(AuthenticationSetup.Cookie);
        return LocalRedirect("/account/login");
    }

    private ProfileGoogleProof? GoogleProof()
    {
        var proof = flows.ReadServerState<ProfileGoogleProof>(HttpContext, GoogleFlow);
        return proof is not null && proof.Session == Session && proof.Proof.Owner == Owner &&
            flows.MatchesBrowser(HttpContext, proof.Proof.Browser) && proof.Available ? proof : null;
    }

    private ProfileContactFlow? ReadContact()
    {
        var contact = flows.ReadServerState<ProfileContactFlow>(HttpContext, ContactFlow);
        return contact is not null && contact.Session == Session && contact.Proof.Owner == Owner && contact.Proof.ExpiresAt > clock.GetUtcNow() &&
            flows.MatchesBrowser(HttpContext, contact.Browser) ? contact : null;
    }

    private void WriteContact(ProfileContactFlow contact) =>
        flows.WriteServerState(HttpContext, ContactFlow, contact, contact.Proof.ExpiresAt - clock.GetUtcNow());

    private IActionResult TooMany() => ProblemPage(new Error("MANAGE_RATE_LIMITED", "Đã hết lượt thử. Hãy thử lại sau."));
}

internal sealed class ProfileGoogleProof(GooglePasswordFlow proof, string session)
{
    private int used;
    internal GooglePasswordFlow Proof { get; } = proof;
    internal string Session { get; } = session;
    internal bool Available => Volatile.Read(ref used) == 0;
    internal string? TakeSubject() => Interlocked.Exchange(ref used, 1) == 0 ? Proof.Subject : null;
}
internal sealed record ProfileContactFlow(string Browser, string Session, AuthorizedContact Proof, VerificationDelivery Delivery);
public sealed record ProfilePage(CustomerRow Row, AccountMethods Methods, bool GoogleEnabled, bool GoogleReady,
    VerificationChannel? PendingChannel, VerificationDelivery? Delivery);

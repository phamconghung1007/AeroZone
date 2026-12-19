using AeroZone.Application;
using AeroZone.Application.Abstractions;
using AeroZone.Application.Common;
using AeroZone.Web.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace AeroZone.Web.Controllers;

public sealed record PortalContactInput(string? Name, string? Phone, string? Notes, bool UpdatePhone)
{
    public string? PaymentMethod { get; init; }
    public override string ToString() => nameof(PortalContactInput);
}

public sealed record PortalConfirmationPage(PortalDraft Draft, PortalQuote Quote, OnlineBookingTerms? Terms, PortalContactInput Contact,
    VerificationDelivery? Delivery, bool GoogleOnly, bool GoogleEnabled, string? Error)
{
    public OnlineBankOffer? BankOffer { get; init; }
}

internal sealed record PortalContactState(DraftOwner Owner, string DraftId, PortalContactInput Input, BookingPhoneProof? Proof,
    VerificationDelivery? Delivery)
{
    public string? GoogleAttempt { get; init; }
}

public sealed partial class PortalController
{
    internal const string GoogleBookingFlow = "booking-contact-google";
    internal const string GoogleBookingDraft = "aerozone:booking-draft";
    internal const string GoogleBookingAttempt = "aerozone:booking-contact-attempt";
    private const string ConfirmationPath = "/portal/booking/confirm";
    internal const string ContactState = "booking-contact";
    private static readonly string[] ContactFields = ["draft", "name", "phone", "notes", "updatePhone", "paymentMethod", "terms", "bankTerms", "requestKey", "password", "code"];

    [HttpGet(ConfirmationPath)]
    public async Task<IActionResult> Confirm(string? draft, CancellationToken ct)
    {
        if (await Owner(ct) is not { } owner || drafts.Read(draft, owner) is not { } value)
            return Missing();
        return await Show(value, owner, State(value, owner)?.Input, null, ct);
    }

    [HttpPost(ConfirmationPath), EnableRateLimiting("booking-create")]
    public async Task<IActionResult> Submit([FromForm] string? draft, [FromForm] PortalContactInput input,
        [FromForm] string? terms, [FromForm] string? bankTerms, [FromForm] string? requestKey, [FromForm] string? code, CancellationToken ct)
    {
        if (!OnlyFields(ContactFields) || !BookingRequest.IsValidKey(requestKey) ||
            input.PaymentMethod is not (null or nameof(OnlinePaymentMethod.PayAtCounter) or nameof(OnlinePaymentMethod.BankTransfer)))
            return BadRequest("Thông tin xác nhận không hợp lệ.");
        var payment = input.PaymentMethod == nameof(OnlinePaymentMethod.BankTransfer)
            ? OnlinePaymentMethod.BankTransfer : OnlinePaymentMethod.PayAtCounter;
        if (await Owner(ct) is not { } owner) return Forbid();
        if (drafts.Read(draft, owner) is not { } value)
        {
            var committed = await booking.ReplayOnlineConfirmationAsync(draft ?? "", new(input.Name, input.Phone, input.Notes),
                input.UpdatePhone, requestKey!, ct, payment);
            if (committed.IsSuccess) return ReceiptRedirect(requestKey!);
            return committed.Error!.Code switch
            {
                "IDEMPOTENCY_CONFLICT" => Conflict(committed.Error.Message),
                "BKG_COMMIT_UNKNOWN" => ReceiptRedirect(requestKey!),
                _ => Missing()
            };
        }
        var acceptedTerms = payment == OnlinePaymentMethod.BankTransfer ? bankTerms : terms;
        if (requestKey != value.RequestKey || acceptedTerms is not { Length: 64 })
            return BadRequest("Thông tin xác nhận không hợp lệ.");
        var proof = MatchingProof(State(value, owner), input, time.GetUtcNow());
        if (proof is not null && code is not null && !flows.Allow("verify", flows.Browser(HttpContext), AuthenticationSetup.Owner(HttpContext)))
            return await Show(value, owner, input, "Đã hết lượt thử. Vui lòng thử lại sau.", ct);
        var result = await booking.ConfirmOnlineAsync(new(value.Slot, new(input.Name, input.Phone, input.Notes), value.Id,
            value.Expires, input.UpdatePhone, acceptedTerms, proof, code) { PaymentMethod = payment }, requestKey, Correlation, ct);
        if (result.IsSuccess)
        {
            drafts.Complete(value.Id, owner);
            flows.ClearServerState(HttpContext, ContactState);
            flows.ClearServerState(HttpContext, GoogleBookingFlow);
            if (result.Data!.PhoneChanged) await HttpContext.SignOutAsync(AuthenticationSetup.Cookie);
            return ReceiptRedirect(requestKey);
        }
        if (result.Error!.Code == "BKG_COMMIT_UNKNOWN") return ReceiptRedirect(requestKey);
        Response.StatusCode = result.Error.Code switch
        {
            "BKG_STALE" or "BKG_OVERLAP" or "BKG_CONCURRENCY" or "IDEMPOTENCY_CONFLICT" => 409,
            "BKG_FORBIDDEN" => 403,
            "BKG_NOT_FOUND" => 404,
            _ => 422
        };
        return await Show(value, owner, input, result.Error.Message, ct);
    }

    [HttpGet("/portal/booking/receipt")]
    public async Task<IActionResult> Receipt(string? key, CancellationToken ct)
    {
        if (!BookingRequest.IsValidKey(key)) return Missing();
        var result = await booking.ReadOnlineConfirmationAsync(key!, ct);
        if (result.Data is { } created) return await RenderBookingResult(created.Id, ct);
        Response.StatusCode = result.Error!.Code == "BKG_COMMIT_UNKNOWN" ? 503 : 404;
        return View("ReceiptPending");
    }

    [HttpPost("/portal/booking/contact/send"), EnableRateLimiting("account-send")]
    public async Task<IActionResult> SendBookingPhone([FromForm] string? draft, [FromForm] PortalContactInput input,
        [FromForm] string? password, CancellationToken ct)
    {
        if (!OnlyFields(ContactFields)) return BadRequest("Thông tin xác nhận không hợp lệ.");
        if (await Owner(ct) is not { } owner || drafts.Read(draft, owner) is not { } value) return Missing();
        var account = AuthenticationSetup.Owner(HttpContext)!;
        var browser = flows.Browser(HttpContext);
        if (!flows.Allow("send", browser, account))
            return await Show(value, owner, input, "Đã hết lượt gửi. Vui lòng thử lại sau.", ct);
        var phone = LoginIdentifier.Parse(input.Phone ?? "").Phone;
        var profile = await profiles.GetAsync(null, ct);
        if (!input.UpdatePhone || phone is null || !profile.IsSuccess ||
            profile.Data is { PhoneVerified: true } row && row.Phone == phone)
            return await Show(value, owner, input, "Chỉ gửi mã khi cần cập nhật số điện thoại hợp lệ.", ct);
        var state = State(value, owner);
        var proof = MatchingProof(state, input, time.GetUtcNow());
        if (proof is null)
        {
            var google = flows.ReadServerState<BookingGoogleProof>(HttpContext, GoogleBookingFlow);
            var googleReady = google is not null && google.DraftId == value.Id && google.Phone == phone &&
                google.Proof.Session == owner.Session && google.Proof.Proof.Owner == account &&
                flows.MatchesBrowser(HttpContext, google.Proof.Proof.Browser) && google.Proof.TakeSubject() is { } subject &&
                await accounts.HasGoogleOwnerAsync(subject, ct, account.Id);
            if (!googleReady && !await accounts.ReauthenticateAsync(account, password ?? "", ct))
                return await Show(value, owner, input, "Vui lòng xác thực lại tài khoản.", ct);
            var nonce = AccountFlowCookies.Nonce();
            proof = new(account, owner.CustomerId, owner.Session, value.Id, nonce,
                BookingRequest.BookingPhoneScope(account, owner.CustomerId, owner.Session, value.Id, phone, nonce), value.Expires);
        }
        var sent = await verification.SendAsync(proof.Scope, ct);
        WriteState(value, new(owner, value.Id, input, proof,
            sent.IsSuccess ? sent.Data : state?.Proof == proof ? state.Delivery : null));
        return await Show(value, owner, input, sent.Error?.Message, ct,
            sent.IsSuccess ? sent.Data : state?.Proof == proof ? state.Delivery : null);
    }

    [HttpPost("/portal/booking/contact/google"), EnableRateLimiting("account-flow")]
    public async Task<IActionResult> BookingGoogle([FromForm] string? draft, [FromForm] PortalContactInput input, CancellationToken ct)
    {
        if (!OnlyFields(ContactFields) || !configuration.GetValue<bool>("Authentication:Google:Enabled") ||
            !input.UpdatePhone || LoginIdentifier.Parse(input.Phone ?? "").Phone is null ||
            await Owner(ct) is not { } owner || drafts.Read(draft, owner) is not { } value)
            return BadRequest("Thông tin xác nhận không hợp lệ.");
        var account = AuthenticationSetup.Owner(HttpContext)!;
        if (await accounts.MethodsAsync(account, ct) is not { LocalPassword: false, Google: true })
            return Forbid();
        var browser = flows.Browser(HttpContext);
        if (!flows.Allow("verify", browser, account)) return StatusCode(429);
        var attempt = AccountFlowCookies.Nonce();
        flows.ClearServerState(HttpContext, GoogleBookingFlow);
        WriteState(value, new(owner, value.Id, input, null, null) { GoogleAttempt = attempt });
        var state = new AuthenticationProperties();
        state.Items[ProfileController.GoogleSessionKey] = owner.Session;
        state.Items[GoogleBookingDraft] = value.Id;
        state.Items[GoogleBookingAttempt] = attempt;
        AuthenticationSetup.WriteGoogleState(state, GoogleAccountOperation.BookingContact, account, browser, time.GetUtcNow());
        return Challenge(state, AuthenticationSetup.Google);
    }

    private IActionResult ReceiptRedirect(string key) => LocalRedirect($"/portal/booking/receipt?key={key}");

    private PortalContactState? State(PortalDraft draft, DraftOwner owner) =>
        flows.ReadServerState<PortalContactState>(HttpContext, ContactState) is { } state &&
        state.DraftId == draft.Id && state.Owner == owner ? state : null;

    private void WriteState(PortalDraft draft, PortalContactState state) =>
        flows.WriteServerState(HttpContext, ContactState, state, draft.Expires - time.GetUtcNow());

    private static BookingPhoneProof? MatchingProof(PortalContactState? state, PortalContactInput input, DateTimeOffset now) =>
        input.UpdatePhone && state?.Proof is { } proof && proof.ExpiresAt > now &&
        proof.Scope.Destination == LoginIdentifier.Parse(input.Phone ?? "").Phone ? proof : null;

    private async Task<IActionResult> Show(PortalDraft draft, DraftOwner owner, PortalContactInput? input, string? error,
        CancellationToken ct, VerificationDelivery? delivery = null)
    {
        var profile = await profiles.GetAsync(null, ct);
        if (!profile.IsSuccess || profile.Data!.Id != owner.CustomerId) return Forbid();
        var contact = input ?? new(profile.Data.Name, profile.Data.Phone, null, false);
        var result = await booking.PreviewOnlineAsync(draft.Slot, ct);
        var methods = await accounts.MethodsAsync(AuthenticationSetup.Owner(HttpContext)!, ct);
        if (MatchingProof(State(draft, owner), contact, time.GetUtcNow()) is not null)
            delivery ??= State(draft, owner)?.Delivery;
        var bankOffer = result.Data?.OnlineTerms is { Deposit: > 0 } terms
            ? await booking.ReadOnlineBankOfferAsync(draft.Slot.CourtId, terms, ct) : null;
        return View("Confirm", new PortalConfirmationPage(draft,
            result.Data is { } quote ? PortalQuote.From(quote) : draft.Quote, result.Data?.OnlineTerms, contact,
            delivery, methods is { LocalPassword: false }, configuration.GetValue<bool>("Authentication:Google:Enabled"),
            error ?? result.Error?.Message) { BankOffer = bankOffer });
    }
}

internal sealed record BookingGoogleProof(string DraftId, string Phone, ProfileGoogleProof Proof);

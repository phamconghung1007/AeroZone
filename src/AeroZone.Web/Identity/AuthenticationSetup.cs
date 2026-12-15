using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using AeroZone.Web.Controllers;
using AeroZone.Application.Abstractions;
using AeroZone.Domain;
using AeroZone.Web.Operations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace AeroZone.Web.Identity;

internal static class AuthenticationSetup
{
    public const string Cookie = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string Google = "Google";
    public const string GoogleRemember = "aerozone:remember";
    internal const string GoogleMode = "aerozone:google-mode";
    internal const string GoogleBrowser = "aerozone:google-browser";
    private const string GoogleOwner = "aerozone:google-owner";
    private const string GoogleStamp = "aerozone:google-stamp";
    private const string GoogleStarted = "aerozone:google-started";
    public const string SessionPolicy = "AccountSession";
    private const string Restricted = "password-change-required";
    private static readonly object Validated = new();
    private static readonly TimeSpan ShortSession = TimeSpan.FromHours(2);

    public static void AddAccountAuthentication(this IServiceCollection services, IConfiguration config)
    {
        var auth = services.AddAuthentication(Cookie).AddCookie(Cookie, options =>
        {
            options.Cookie.Name = "__Host-aerozone";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.LoginPath = "/account/login";
            options.AccessDeniedPath = "/error/403";
            options.ExpireTimeSpan = ShortSession;
            options.SlidingExpiration = true;
            options.Events.OnValidatePrincipal = ValidateAsync;
            options.Events.OnSigningOut = context =>
            {
                if (SessionBinding(context.HttpContext.User) is { } session)
                {
                    context.HttpContext.RequestServices.GetRequiredService<IBookingLookupSessions>().Revoke(session);
                    context.HttpContext.RequestServices.GetRequiredService<PortalDrafts>().Revoke(session);
                }
                return Task.CompletedTask;
            };
            var redirectToLogin = options.Events.OnRedirectToLogin;
            options.Events.OnRedirectToLogin = context =>
            {
                if (context.Request.Path.StartsWithSegments("/hubs/schedule"))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                }
                if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<BookingJsonAttribute>() is not null)
                    return BookingJsonAttribute.RejectAsync(context.HttpContext, 401, new("AUTH_REQUIRED", "Vui lòng đăng nhập lại."));
                if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<ScheduleJsonAttribute>() is not null)
                    return ScheduleJsonAttribute.RejectAsync(context.HttpContext, StatusCodes.Status401Unauthorized);
                return redirectToLogin(context);
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                if (context.Request.Path.StartsWithSegments("/hubs/schedule"))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                }
                if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<BookingJsonAttribute>() is not null)
                    return BookingJsonAttribute.RejectAsync(context.HttpContext, 403, new("BKG_FORBIDDEN", "Bạn không có quyền thực hiện thao tác này."));
                if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<ScheduleJsonAttribute>() is not null)
                    return ScheduleJsonAttribute.RejectAsync(context.HttpContext, StatusCodes.Status403Forbidden);
                if (context.HttpContext.Items.TryGetValue(Validated, out var entry) && entry is AccountSession { MustChangePassword: true })
                    context.Response.Redirect("/account/password-required");
                else if (context.Request.Path.StartsWithSegments("/manage") ||
                    context.Request.Path.StartsWithSegments("/ops/customers") ||
                    context.Request.Path.StartsWithSegments("/account/profile"))
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                else
                    context.Response.Redirect("/error/403");
                return Task.CompletedTask;
            };
        });
        services.AddOptions<CookieAuthenticationOptions>(Cookie)
            .Configure<TimeProvider>((options, clock) => options.TimeProvider = clock);

        if (config.GetValue<bool>("Authentication:Google:Enabled"))
        {
            auth.AddOpenIdConnect(Google, options =>
            {
                options.Authority = "https://accounts.google.com";
                options.ClientId = config["Authentication:Google:ClientId"];
                options.ClientSecret = config["Authentication:Google:ClientSecret"];
                options.CallbackPath = "/signin-google";
                options.SignInScheme = Cookie;
                options.RequireHttpsMetadata = true;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                options.SaveTokens = false;
                options.MapInboundClaims = false;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.TokenValidationParameters.ValidIssuers = ["https://accounts.google.com", "accounts.google.com"];
                options.TokenValidationParameters.ValidateIssuer = true;
                options.TokenValidationParameters.ValidateAudience = true;
                options.TokenValidationParameters.ValidateLifetime = true;
                options.TokenValidationParameters.RequireSignedTokens = true;
                options.ProtocolValidator.RequireNonce = true;
                options.Events.OnRedirectToIdentityProvider = context =>
                {
                    context.ProtocolMessage.RedirectUri = PublicOrigin(config).GetLeftPart(UriPartial.Authority) + "/signin-google";
                    if (context.Properties.Items.TryGetValue(GoogleMode, out var mode))
                    {
                        if (mode == "Register")
                            context.ProtocolMessage.Scope = "openid email";
                        else
                        {
                            context.ProtocolMessage.Prompt = "select_account";
                            context.ProtocolMessage.SetParameter("claims", """{"id_token":{"auth_time":{"essential":true}}}""");
                        }
                    }
                    return Task.CompletedTask;
                };
                options.Events.OnTicketReceived = CompleteGoogleAsync;
                options.Events.OnRemoteFailure = async context =>
                {
                    context.HandleResponse();
                    await context.HttpContext.RequestServices.GetRequiredService<IAccountAuthentication>()
                        .RecordGoogleFailureAsync(Correlation(context.HttpContext), context.HttpContext.RequestAborted);
                    context.Response.Redirect("/account/login?googleError=1");
                };
            });
        }

        services.AddAuthorization(options =>
        {
            var authenticated = new AuthorizationPolicyBuilder(Cookie).RequireAuthenticatedUser()
                .RequireAssertion(context => HasSession(context, allowRestricted: false)).Build();
            options.FallbackPolicy = authenticated;
            options.DefaultPolicy = authenticated;
            options.AddPolicy(SessionPolicy, policy => policy.RequireAuthenticatedUser()
                .RequireAssertion(context => HasSession(context, allowRestricted: true)));
            AddRolePolicy(options, "Admin", Role.Admin);
            AddRolePolicy(options, "ManagerUp", Role.Admin, Role.Manager);
            AddRolePolicy(options, "Operations", Role.Admin, Role.Manager, Role.Staff);
            AddRolePolicy(options, "Customer", Role.Customer);
        });

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("login", ByConnectionIp);
            options.AddPolicy("account-flow", ByConnectionIp);
            options.AddPolicy("account-send", ByConnectionIp);
            options.AddPolicy("account-verify", ByConnectionIp);
            options.AddPolicy("customer-lookup", ByConnectionIp);
            options.AddPolicy("booking-create", context => BookingLimit(context, 30));
            options.AddPolicy("booking-preview", context => BookingLimit(context, 90));
            options.AddPolicy("booking-search", context => BookingLimit(context, 60));
            options.AddPolicy("booking-quick-add", context => BookingLimit(context, 15));
            options.AddPolicy("booking-record-deposit", context => BookingLimit(context, 15));
            options.AddPolicy("booking-check-in", context => BookingLimit(context, 30));
            options.AddPolicy("booking-deposit-status", context => BookingLimit(context, 30));
            options.AddPolicy("booking-settlement", context => BookingLimit(context, 15));
            options.AddPolicy("booking-settlement-status", context => BookingLimit(context, 30));
            options.OnRejected = async (rejection, ct) =>
            {
                var http = rejection.HttpContext;
                if (http.GetEndpoint()?.Metadata.GetMetadata<BookingJsonAttribute>() is null)
                    return;
                var delay = rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry) ? retry : TimeSpan.FromMinutes(1);
                http.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(delay.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                await BookingJsonAttribute.RejectAsync(http, 429, new("BKG_RATE_LIMIT", "Đã hết lượt. Vui lòng thử lại sau."));
            };
            options.AddPolicy("registration", context => RateLimitPartition.GetSlidingWindowLimiter(ConnectionIp(context),
                _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 5, Window = TimeSpan.FromHours(1), SegmentsPerWindow = 60
                }));
            options.AddPolicy("google-callback", ByConnectionIp);
        });
    }

    private static RateLimitPartition<string> ByConnectionIp(HttpContext context) =>
        RateLimitPartition.GetFixedWindowLimiter(ConnectionIp(context),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) });

    private static RateLimitPartition<string> BookingLimit(HttpContext context, int permits) => Owner(context) is { } actor
        ? RateLimitPartition.GetSlidingWindowLimiter(actor.Id.ToString(CultureInfo.InvariantCulture),
            _ => new SlidingWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6 })
        : RateLimitPartition.GetNoLimiter("unauthenticated");

    private static string ConnectionIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown";

    internal static Guid Correlation(HttpContext context)
    {
        if (context.Items.TryGetValue(typeof(Guid), out var value) && value is Guid id)
            return id;
        var correlation = Guid.NewGuid();
        context.Items[typeof(Guid)] = correlation;
        return correlation;
    }

    internal static Uri PublicOrigin(IConfiguration config)
    {
        var value = config["Authentication:PublicOrigin"] ?? "https://localhost:18443";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var origin) || origin.Scheme != Uri.UriSchemeHttps ||
            origin.AbsolutePath != "/" || origin.UserInfo.Length != 0 || origin.Query.Length != 0 || origin.Fragment.Length != 0)
            throw new DeliveryConfigurationException("Authentication public origin must be an HTTPS origin.");
        return origin;
    }

    internal static string Destination(AccountSession session, string? returnUrl) =>
        session.MustChangePassword ? "/account/password-required" :
        SafeReturnUrl(returnUrl) ?? (session.Identity.Role == Role.Customer ? "/portal/search" : "/ops/schedule");

    internal static string? SafeReturnUrl(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 2048)
            return null;
        var decoded = value;
        for (var round = 0; round < 5; round++)
        {
            if (decoded[0] != '/' || decoded.StartsWith("//", StringComparison.Ordinal) ||
                decoded.Contains('\\') || decoded.Any(char.IsControl))
                return null;
            var next = Uri.UnescapeDataString(decoded);
            if (next == decoded)
                return value;
            decoded = next;
        }
        return null;
    }

    internal static Task SignInAsync(HttpContext context, AccountSession session, bool rememberMe)
    {
        var identity = session.Identity;
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, identity.Id.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, identity.Username), new(ClaimTypes.Role, identity.Role.ToString()),
            new("stamp", session.SecurityStamp), new(Restricted, session.MustChangePassword ? "1" : "0"),
            new("aerozone:session", AccountFlowCookies.Nonce())
        };
        if (identity.BranchId is int branch) claims.Add(new("branch", branch.ToString(CultureInfo.InvariantCulture)));
        if (identity.CustomerId is int customer) claims.Add(new("customer", customer.ToString(CultureInfo.InvariantCulture)));
        var persistent = identity.Role == Role.Customer && rememberMe && !session.MustChangePassword;
        var now = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
        return context.SignInAsync(Cookie, new ClaimsPrincipal(new ClaimsIdentity(claims, Cookie)),
            new AuthenticationProperties
            {
                IsPersistent = persistent, IssuedUtc = now,
                ExpiresUtc = now + (persistent ? TimeSpan.FromDays(14) : ShortSession),
                AllowRefresh = identity.Role != Role.Customer && !session.MustChangePassword
            });
    }

    private static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var identity = HttpContextCurrentUser.ReadIdentity(context.Principal);
        var claims = context.Principal?.Identity as ClaimsIdentity;
        if (identity is not null && claims is not null &&
            HttpContextCurrentUser.TryReadClaim(claims, "stamp", out var stamp) && !string.IsNullOrEmpty(stamp) &&
            HttpContextCurrentUser.TryReadClaim(claims, Restricted, out var restricted) && restricted is "0" or "1")
        {
            var service = context.HttpContext.RequestServices.GetRequiredService<IAccountAuthentication>();
            var current = await service.FindSessionAsync(identity.Id, context.HttpContext.RequestAborted);
            if (current is not null && current.Identity == identity && current.SecurityStamp == stamp &&
                current.MustChangePassword == (restricted == "1"))
            {
                context.HttpContext.Items[Validated] = current;
                return;
            }
        }
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(Cookie);
    }

    private static bool HasSession(AuthorizationHandlerContext context, bool allowRestricted) =>
        context.Resource is HttpContext http && http.Items.TryGetValue(Validated, out var entry) &&
        entry is AccountSession session && (allowRestricted || !session.MustChangePassword) &&
        http.RequestServices.GetRequiredService<ICurrentUser>().Identity == session.Identity;

    internal static AccountOwner? Owner(HttpContext http) =>
        http.Items.TryGetValue(Validated, out var entry) && entry is AccountSession session
            ? new AccountOwner(session.Identity.Id, session.SecurityStamp) : null;

    internal static string? SessionBinding(ClaimsPrincipal? principal) => SingleClaim(principal, "aerozone:session");

    internal static void WriteGoogleState(AuthenticationProperties state, GoogleAccountOperation mode,
        AccountOwner owner, string browser, DateTimeOffset now)
    {
        state.Items[GoogleMode] = mode.ToString();
        state.Items[GoogleBrowser] = browser;
        state.Items[GoogleOwner] = owner.Id.ToString(CultureInfo.InvariantCulture);
        state.Items[GoogleStamp] = owner.SecurityStamp;
        state.Items[GoogleStarted] = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
    }

    private static void AddRolePolicy(AuthorizationOptions options, string name, params Role[] roles) =>
        options.AddPolicy(name, policy => policy.RequireAuthenticatedUser()
            .RequireAssertion(context => HasSession(context, allowRestricted: false) &&
                HttpContextCurrentUser.ReadIdentity(context.User) is { } identity && roles.Contains(identity.Role)));

    private static async Task CompleteGoogleAsync(TicketReceivedContext context)
    {
        context.HandleResponse();
        var http = context.HttpContext;
        var service = http.RequestServices.GetRequiredService<IAccountAuthentication>();
        var subject = context.Principal?.FindAll("sub").Select(claim => claim.Value).ToArray() ?? [];
        if (context.Properties?.Items.TryGetValue(GoogleMode, out var mode) == true)
        {
            if (!await HandleLifecycleGoogleAsync(context, mode, subject.Length == 1 ? subject[0] : null))
            {
                await service.RecordGoogleFailureAsync(Correlation(http), http.RequestAborted);
                http.Response.Redirect("/account/login?googleError=1");
            }
            return;
        }
        var login = await service.LoginWithGoogleAsync(subject.Length == 1 ? subject[0] : string.Empty,
            Correlation(http), http.RequestAborted);
        if (!login.IsSuccess)
        {
            http.Response.Redirect("/account/login?googleError=1");
            return;
        }
        var session = login.Data!;
        var remember = context.Properties?.Items.TryGetValue(GoogleRemember, out var value) == true && value == "1";
        await SignInAsync(http, session, remember);
        http.Response.Redirect(Destination(session, context.ReturnUri));
    }

    private static async Task<bool> HandleLifecycleGoogleAsync(TicketReceivedContext context, string? mode, string? subject)
    {
        if (!GoogleRegistration.ValidSubject(subject) || context.Properties is null)
            return false;
        var http = context.HttpContext;
        var state = context.Properties.Items;
        var flows = http.RequestServices.GetRequiredService<AccountFlowCookies>();
        if (!state.TryGetValue(GoogleBrowser, out var browser) || !flows.MatchesBrowser(http, browser))
            return false;

        var lifecycle = http.RequestServices.GetRequiredService<IAccountLifecycle>();
        if (mode == "Register")
        {
            if (await lifecycle.HasGoogleOwnerAsync(subject!, http.RequestAborted))
            {
                var authentication = http.RequestServices.GetRequiredService<IAccountAuthentication>();
                var login = await authentication.LoginWithGoogleAsync(subject!, Correlation(http), http.RequestAborted);
                if (!login.IsSuccess)
                    return false;
                await SignInAsync(http, login.Data!, rememberMe: false);
                http.Response.Redirect(Destination(login.Data!, null));
                return true;
            }
            var trusted = GoogleRegistration.GetTrustedEmail(SingleClaim(context.Principal, "email"),
                SingleClaim(context.Principal, "email_verified"), SingleClaim(context.Principal, "hd"));
            AccountFlowCookies.Clear(http, AccountLifecycleController.RegisterFlow);
            flows.Write(http, AccountLifecycleController.GoogleFlow,
                new AccountGoogleFlow(browser!, new GoogleRegistration(subject!, trusted)), TimeSpan.FromMinutes(20));
            http.Response.Redirect("/account/register");
            return true;
        }

        // The remote handler runs before the normal cookie middleware populates HttpContext.User.
        var local = await http.AuthenticateAsync(Cookie);
        var owner = Owner(http);
        var now = http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow().ToUnixTimeSeconds();
        if (!local.Succeeded || owner is null || local.Principal?.IsInRole(nameof(Role.Customer)) != true ||
            !Enum.TryParse<GoogleAccountOperation>(mode, out var operation) || !Enum.IsDefined(operation) ||
            !state.TryGetValue(GoogleOwner, out var ownerId) || ownerId != owner.Id.ToString(CultureInfo.InvariantCulture) ||
            !state.TryGetValue(GoogleStamp, out var stamp) || stamp != owner.SecurityStamp ||
            !state.TryGetValue(GoogleStarted, out var startTime) ||
            !long.TryParse(startTime, NumberStyles.None, CultureInfo.InvariantCulture, out var started) ||
            started < now - 300 || started > now ||
            !long.TryParse(SingleClaim(context.Principal, "auth_time"), NumberStyles.None, CultureInfo.InvariantCulture, out var authenticated) ||
            authenticated < started - 5 || authenticated > now + 5)
            return false;

        if (operation is GoogleAccountOperation.SetPassword or GoogleAccountOperation.Contact or GoogleAccountOperation.BookingContact)
        {
            var contact = operation is GoogleAccountOperation.Contact or GoogleAccountOperation.BookingContact;
            var session = SessionBinding(local.Principal);
            if (contact && (session is null || !state.TryGetValue(ProfileController.GoogleSessionKey, out var prior) || session != prior))
                return false;
            if (!await lifecycle.HasGoogleOwnerAsync(subject!, http.RequestAborted, owner.Id))
                return false;
            var proof = new GooglePasswordFlow(browser!, owner, subject!);
            if (operation == GoogleAccountOperation.BookingContact)
            {
                var pending = flows.ReadServerState<PortalContactState>(http, PortalController.ContactState);
                if (!state.TryGetValue(PortalController.GoogleBookingDraft, out var draft) || draft is not { Length: 64 } ||
                    !draft.All(Uri.IsHexDigit) || pending is null || pending.DraftId != draft ||
                    !state.TryGetValue(PortalController.GoogleBookingAttempt, out var attempt) ||
                    attempt is not { Length: 64 } || pending.GoogleAttempt != attempt ||
                    pending.Owner.Session != session || pending.Owner.Stamp != owner.SecurityStamp ||
                    http.RequestServices.GetRequiredService<PortalDrafts>().Read(draft, pending.Owner) is null ||
                    LoginIdentifier.Parse(pending.Input.Phone ?? "").Phone is not { } phone)
                    return false;
                flows.WriteServerState(http, PortalController.GoogleBookingFlow,
                    new BookingGoogleProof(draft, phone, new(proof, session!)), TimeSpan.FromMinutes(5));
                http.Response.Redirect($"/portal/booking/confirm?draft={draft}");
                return true;
            }
            if (contact)
                flows.WriteServerState(http, ProfileController.GoogleFlow, new ProfileGoogleProof(proof, session!), TimeSpan.FromMinutes(5));
            else
                flows.Write(http, AccountLifecycleController.PasswordFlow, proof, TimeSpan.FromMinutes(5));
            http.Response.Redirect(contact ? "/account/profile" : "/account/password");
            return true;
        }
        var changed = await lifecycle.ChangeGoogleAsync(owner, operation, subject!, Correlation(http), http.RequestAborted);
        if (!changed.IsSuccess)
            return false;
        await http.SignOutAsync(Cookie);
        http.Response.Redirect("/account/login");
        return true;
    }

    private static string? SingleClaim(ClaimsPrincipal? principal, string name)
    {
        var claims = principal?.FindAll(name).Take(2).ToArray();
        return claims is { Length: 1 } ? claims[0].Value : null;
    }
}

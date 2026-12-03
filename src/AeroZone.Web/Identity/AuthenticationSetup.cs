using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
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
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.Redirect(context.HttpContext.Items.TryGetValue(Validated, out var entry) &&
                    entry is AccountSession { MustChangePassword: true } ? "/account/password-required" : "/error/403");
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
            options.AddPolicy("google-callback", ByConnectionIp);
        });
    }

    private static RateLimitPartition<string> ByConnectionIp(HttpContext context) =>
        RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.MapToIPv6().ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) });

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
            new("stamp", session.SecurityStamp), new(Restricted, session.MustChangePassword ? "1" : "0")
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
}

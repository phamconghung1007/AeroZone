using AeroZone.Application.Abstractions;
using AeroZone.Infrastructure;
using AeroZone.Infrastructure.Time;
using AeroZone.Web.Identity;
using AeroZone.Web.Controllers;
using AeroZone.Web.Operations;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

if (args is ["--verify-aspnet-runtime"])
    return AspNetRuntime.Verify(Console.Out) ? 0 : 2;

var otpMaintenance = args is ["--otp-maintenance"];
var maintenance = otpMaintenance || args.Any(arg => arg is "--seed-only" or "--verify" or "--fixtures");
var builder = WebApplication.CreateBuilder(maintenance ? [] : args);
// The request URL on an OIDC callback contains a one-time authorization code.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddInfrastructure(builder.Configuration, maintenance, otpMaintenance,
    allowFakeBankPayments: builder.Environment.IsDevelopment());
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IClock, VietnamClock>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpContextCurrentUser>();
if (!maintenance)
{
    try
    {
        builder.Services.AddConfiguredDelivery(builder.Configuration, builder.Environment);
        _ = AuthenticationSetup.PublicOrigin(builder.Configuration);
        builder.Services.AddAccountAuthentication(builder.Configuration);
        builder.Services.AddSingleton<AccountFlowCookies>();
        builder.Services.AddSingleton<PortalDrafts>();
        if (builder.Environment.IsDevelopment() && builder.Configuration["Authentication:DevelopmentKeyDirectory"] is { Length: > 0 } keyDirectory)
            builder.Services.AddDataProtection().SetApplicationName("AeroZone.Development")
                .PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
        builder.Services.AddAntiforgery(options =>
        {
            options.Cookie.Name = "__Host-aerozone-csrf";
            options.Cookie.Path = "/";
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });
    }
    catch (DeliveryConfigurationException error)
    {
        Console.Error.WriteLine($"AeroZone startup configuration rejected: {error.Message}");
        return 2;
    }
    if (!AspNetRuntime.Verify(Console.Out))
        return 2;
    builder.Services.AddSignalR();
    builder.Services.AddSingleton<IBookingNotifier, SignalRBookingNotifier>();
    builder.Services.AddHostedService<BookingMaintenanceWorker>();
    builder.Services.AddHealthChecks().AddCheck<SqlReadinessCheck>(
        "sql", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));
}

var app = builder.Build();

if (maintenance)
{
    await using (app)
        return otpMaintenance ? await OtpMaintenanceCommand.RunAsync(app) : await DatabaseCommand.RunAsync(args, app);
}

if (!app.Environment.IsDevelopment())
    app.UseHsts();

var publicOrigin = AuthenticationSetup.PublicOrigin(app.Configuration);
var websocketOrigin = new UriBuilder(publicOrigin) { Scheme = "wss" }.Uri.GetLeftPart(UriPartial.Authority);
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["Content-Security-Policy"] = $"default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self' {websocketOrigin}; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";

    var path = context.Request.Path;
    if (path.StartsWithSegments("/hubs/schedule") && context.Request.Headers.TryGetValue("Origin", out var originHeader) &&
        (originHeader.Count != 1 || !string.Equals(originHeader[0], publicOrigin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase)))
    {
        headers.CacheControl = "no-store";
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    var publicHttp = path == "/" || path == "/health/live" || path == "/health/ready" || path.StartsWithSegments("/css") || path.StartsWithSegments("/js");
    if (!context.Request.IsHttps && !publicHttp)
    {
        headers.CacheControl = "no-store";
        if ((HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)) && path != "/signin-google")
        {
            var origin = AuthenticationSetup.PublicOrigin(app.Configuration);
            context.Response.Redirect(origin.GetLeftPart(UriPartial.Authority) + path.ToUriComponent() + context.Request.QueryString.ToUriComponent());
        }
        else
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }
    if (path == "/signin-google")
    {
        var origin = AuthenticationSetup.PublicOrigin(app.Configuration);
        if (!string.Equals(context.Request.Host.Host, origin.Host, StringComparison.OrdinalIgnoreCase) ||
            (context.Request.Host.Port ?? 443) != origin.Port)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
    }
    context.Response.OnStarting(() =>
    {
        if (context.User.Identity?.IsAuthenticated == true || context.GetEndpoint()?.Metadata.GetMetadata<IAuthorizeData>() is not null ||
            path.StartsWithSegments("/account") || path == "/signin-google")
            headers.CacheControl = "no-store";
        return Task.CompletedTask;
    });
    await next();
});
app.UseStaticFiles();
app.UseRouting();
app.Use(async (context, next) =>
{
    if (context.GetEndpoint()?.Metadata.GetMetadata<BookingJsonAttribute>() is null)
    {
        await next(context);
        return;
    }

    try { await next(context); }
    catch (Exception error) when (!context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
    {
        await BookingJsonAttribute.RejectUnexpectedAsync(context, error);
    }
});
app.UseAuthentication();
app.Use((context, next) =>
{
    ManagementAuditBoundary.Observe(context);
    return next(context);
});
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();
app.MapHub<ScheduleHub>("/hubs/schedule", options =>
{
    options.CloseOnAuthenticationExpiration = true;
    options.AllowStatefulReconnects = false;
});
app.MapMethods("/signin-google", ["GET", "POST"], () => Results.NotFound())
    .AllowAnonymous().RequireRateLimiting("google-callback");
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") })
    .AllowAnonymous();
app.Run();
return 0;

public partial class Program
{
}

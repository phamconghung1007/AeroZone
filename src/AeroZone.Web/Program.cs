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

var maintenance = args.Any(arg => arg is "--seed-only" or "--verify" or "--fixtures");
var builder = WebApplication.CreateBuilder(maintenance ? [] : args);
// The request URL on an OIDC callback contains a one-time authorization code.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

builder.Services.AddControllersWithViews(options => options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddInfrastructure(builder.Configuration, maintenance);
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
    builder.Services.AddHealthChecks().AddCheck<SqlReadinessCheck>(
        "sql", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));
}

var app = builder.Build();

if (maintenance)
{
    await using (app)
        return await DatabaseCommand.RunAsync(args, app);
}

if (!app.Environment.IsDevelopment())
    app.UseHsts();

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";

    var path = context.Request.Path;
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

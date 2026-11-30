using AeroZone.Application.Abstractions;
using AeroZone.Infrastructure;
using AeroZone.Infrastructure.Time;
using AeroZone.Web.Identity;
using AeroZone.Web.Operations;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var maintenance = args.Any(arg => arg is "--seed-only" or "--verify" or "--fixtures");
var builder = WebApplication.CreateBuilder(maintenance ? [] : args);

builder.Services.AddControllersWithViews();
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

app.MapControllers();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") })
    .AllowAnonymous();
app.Run();
return 0;

public partial class Program
{
}

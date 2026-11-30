using AeroZone.Application.Abstractions;
using AeroZone.Infrastructure;
using AeroZone.Infrastructure.Time;
using AeroZone.Web.Identity;
using AeroZone.Web.Operations;

var maintenance = args.Any(arg => arg is "--seed-only" or "--verify" or "--fixtures");
var builder = WebApplication.CreateBuilder(maintenance ? [] : args);

builder.Services.AddControllersWithViews();
builder.Services.AddInfrastructure(builder.Configuration, maintenance);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IClock, VietnamClock>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpContextCurrentUser>();

var app = builder.Build();

if (maintenance)
{
    await using (app)
        return await DatabaseCommand.RunAsync(args, app);
}

app.MapControllers();
app.Run();
return 0;

public partial class Program
{
}

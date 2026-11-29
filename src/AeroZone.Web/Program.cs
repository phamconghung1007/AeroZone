using AeroZone.Application.Abstractions;
using AeroZone.Infrastructure;
using AeroZone.Infrastructure.Time;
using AeroZone.Web.Identity;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IClock, VietnamClock>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpContextCurrentUser>();

var app = builder.Build();

app.MapControllers();
app.Run();

public partial class Program
{
}

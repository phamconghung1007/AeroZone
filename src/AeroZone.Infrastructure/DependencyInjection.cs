using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Persistence.Seeding;
using AeroZone.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AeroZone.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, bool maintenance = false)
    {
        // The provider can build the model even when no database is configured.
        var connectionName = maintenance ? "Maintenance" : "Default";
        services.AddDbContextFactory<AppDbContext>(options => options.UseSqlServer(configuration.GetConnectionString(connectionName)));
        services.AddSingleton<PasswordHasher>();
        services.AddScoped<DatabaseSeeder>();
        services.AddScoped<DatabaseVerifier>();
        return services;
    }
}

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
        var connectionString = configuration.GetConnectionString(maintenance ? "Maintenance" : "Default");

        // The provider can build the model even when no database is configured.
        services.AddDbContextFactory<AppDbContext>(options => options.UseSqlServer(connectionString));
        services.AddSingleton<PasswordHasher>();
        services.AddScoped<DatabaseSeeder>();
        services.AddScoped<DatabaseVerifier>();
        return services;
    }
}

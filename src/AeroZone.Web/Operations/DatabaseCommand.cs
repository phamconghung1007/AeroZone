using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Persistence.Seeding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AeroZone.Web.Operations;

internal static class DatabaseCommand
{
    public static async Task<int> RunAsync(string[] args, WebApplication app)
    {
        var seedOnly = args is ["--seed-only"];
        var fixtures = args is ["--verify", "--fixtures"];
        if (!seedOnly && !fixtures && args is not ["--verify"])
        {
            Console.Error.WriteLine("Use --seed-only, --verify, or --verify --fixtures.");
            return 2;
        }

        try
        {
            if (seedOnly)
                DevelopmentDatabase.RequireDemoSeed(app.Environment.IsDevelopment(),
                    app.Configuration.GetValue<bool>("AeroZone:Database:AllowDemoSeed"));
            DevelopmentDatabase.RequireLocalTarget(app.Configuration.GetConnectionString("Maintenance"));

            await using var scope = app.Services.CreateAsyncScope();
            var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
            var cancellationToken = app.Lifetime.ApplicationStopping;
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            await DevelopmentDatabase.CheckEngineAsync(db, cancellationToken);

            if (seedOnly)
            {
                await DatabaseVerifier.RequireInitialMigrationAsync(db, cancellationToken);
                await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync(db, cancellationToken);
                Console.WriteLine("AeroZone demo seed committed.");
            }
            else
            {
                await scope.ServiceProvider.GetRequiredService<DatabaseVerifier>().VerifyAsync(db, Console.Out, fixtures, cancellationToken);
            }
            return 0;
        }
        catch (SqlException exception)
        {
            Console.Error.WriteLine($"Database operation failed with SQL Server error {exception.Number}.");
        }
        catch (InvalidOperationException exception)
        {
            Console.Error.WriteLine(exception.Message);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Database operation failed ({exception.GetType().Name}).");
        }
        return 1;
    }
}

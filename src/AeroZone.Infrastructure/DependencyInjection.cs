using AeroZone.Application.Abstractions;
using AeroZone.Infrastructure.Persistence;
using AeroZone.Infrastructure.Persistence.Seeding;
using AeroZone.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AeroZone.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, bool maintenance = false,
        bool otpMaintenance = false, bool allowFakeBankPayments = false)
    {
        // The provider can build the model even when no database is configured.
        var connectionName = otpMaintenance ? "OtpMaintenance" : maintenance ? "Maintenance" : "Default";
        services.AddDbContextFactory<AppDbContext>(options => options.UseSqlServer(configuration.GetConnectionString(connectionName)));
        services.AddSingleton(_ =>
        {
            var configured = configuration["Authentication:PasswordWorkFactor"];
            if (configured is null)
                return new PasswordHasher(12);
            return int.TryParse(configured, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var cost) && cost is >= 11 and <= 16 ? new PasswordHasher(cost)
                : throw new InvalidOperationException("Authentication password work factor must be between 11 and 16.");
        });
        services.AddScoped<IAccountAuthentication, SqlAuthenticationService>();
        services.AddSingleton(new OtpCryptography(configuration));
        services.AddScoped<SqlVerificationService>();
        services.AddScoped<IVerificationService>(services => services.GetRequiredService<SqlVerificationService>());
        services.AddScoped<IAccountLifecycle, SqlAccountLifecycle>();
        services.AddScoped<Management.ManagementStore>();
        services.AddScoped<IManagementFailureAudit>(provider => provider.GetRequiredService<Management.ManagementStore>());
        services.AddScoped<IAuditAdministration, Management.AuditAdministration>();
        services.AddScoped<IBranchManagement, Management.BranchManagement>();
        services.AddScoped<Management.CourtManagement>();
        services.AddScoped<ICourtManagement>(provider => provider.GetRequiredService<Management.CourtManagement>());
        services.AddScoped<IAvailableCourts>(provider => provider.GetRequiredService<Management.CourtManagement>());
        services.AddScoped<IUserAdministration, Management.UserAdministration>();
        services.AddScoped<Management.CustomerAdministration>();
        services.AddSingleton<Bookings.ExactPhoneSelectionProofs>();
        services.AddSingleton<IBookingLookupSessions>(provider => provider.GetRequiredService<Bookings.ExactPhoneSelectionProofs>());
        services.AddScoped<ICustomerOperations>(provider => provider.GetRequiredService<Management.CustomerAdministration>());
        services.AddScoped<ICustomerProfile>(provider => provider.GetRequiredService<Management.CustomerAdministration>());
        services.AddScoped<ITierAdministration, Management.TierAdministration>();
        services.AddSingleton<Management.SettingsPreviewCache>();
        services.AddScoped<Management.SettingsAdministration>();
        services.AddScoped<ISettingsAdministration>(provider => provider.GetRequiredService<Management.SettingsAdministration>());
        services.AddScoped<ISettingsPreview>(provider => provider.GetRequiredService<Management.SettingsAdministration>());
        services.AddScoped<Management.PriceRuleAdministration>();
        services.AddScoped<IPriceRuleAdministration>(provider => provider.GetRequiredService<Management.PriceRuleAdministration>());
        services.AddScoped<ICurrentPrices>(provider => provider.GetRequiredService<Management.PriceRuleAdministration>());
        services.AddScoped<IAvailabilityService, Bookings.SqlAvailabilityService>();
        services.AddSingleton(new Bookings.FakeOnlineBankAccounts(configuration, allowFakeBankPayments));
        services.AddScoped<Bookings.SqlBookingService>();
        services.AddScoped<IBookingService>(provider => provider.GetRequiredService<Bookings.SqlBookingService>());
        services.AddSingleton<IBookingNotifier, Bookings.NoBookingNotifier>();
        services.AddScoped<Bookings.BookingNotifications>();
        services.AddScoped<IBookingMaintenance, Bookings.SqlBookingMaintenance>();
        services.AddScoped<IWalkInService>(provider => provider.GetRequiredService<Bookings.SqlBookingService>());
        services.AddScoped<IFixedScheduleService, Bookings.SqlFixedScheduleService>();
        services.AddScoped<IBookingLifecycleService, Bookings.SqlBookingLifecycleService>();
        services.AddScoped<IBookingReversalService, Bookings.SqlBookingReversals>();
        services.AddScoped<IInvoiceService, Bookings.SqlBookingReversals>();
        services.AddScoped<Bookings.SqlScheduleService>();
        services.AddScoped<IScheduleService>(provider => provider.GetRequiredService<Bookings.SqlScheduleService>());
        services.AddScoped<IScheduleSubscription>(provider => provider.GetRequiredService<Bookings.SqlScheduleService>());
        services.AddScoped<DatabaseSeeder>();
        services.AddScoped<DatabaseVerifier>();
        if (otpMaintenance)
            services.AddScoped<OtpMaintenance>();
        return services;
    }
}

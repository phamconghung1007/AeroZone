using AeroZone.Infrastructure.Security;
using Microsoft.Data.SqlClient;

namespace AeroZone.Web.Operations;

internal static class OtpMaintenanceCommand
{
    public static async Task<int> RunAsync(WebApplication app)
    {
        try
        {
            var connection = new SqlConnectionStringBuilder(app.Configuration.GetConnectionString("OtpMaintenance"));
            if (connection.IntegratedSecurity || connection.UserID != "aerozone_otp_maintenance" ||
                string.IsNullOrEmpty(connection.InitialCatalog) || string.IsNullOrEmpty(connection.Password))
            {
                Console.Error.WriteLine("OTP maintenance requires the dedicated SQL login and an explicit database.");
                return 2;
            }
            await using var scope = app.Services.CreateAsyncScope();
            using var stopping = new CancellationTokenSource();
            ConsoleCancelEventHandler handler = (_, args) => { args.Cancel = true; stopping.Cancel(); };
            Console.CancelKeyPress += handler;
            try
            {
                var result = await scope.ServiceProvider.GetRequiredService<OtpMaintenance>().RunAsync(stopping.Token);
                Console.WriteLine($"OTP maintenance closed={result.Closed} deleted={result.Deleted}.");
                return 0;
            }
            finally { Console.CancelKeyPress -= handler; }
        }
        catch (Exception)
        {
            Console.Error.WriteLine("OTP maintenance did not finish.");
            return 1;
        }
    }
}

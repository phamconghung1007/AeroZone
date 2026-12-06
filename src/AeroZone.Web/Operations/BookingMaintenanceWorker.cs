using AeroZone.Application.Abstractions;

namespace AeroZone.Web.Operations;

internal sealed class BookingMaintenanceWorker(IServiceScopeFactory scopes, TimeProvider timeProvider, IConfiguration configuration,
    ILogger<BookingMaintenanceWorker> logger) : BackgroundService
{
    private const int BatchSize = 64;
    private const int MaxBatchesPerCycle = 4;
    private int cursor;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue<bool>("Workers:Enabled"))
            return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60), timeProvider);
        do
        {
            try { await ScanAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception) { logger.LogWarning("Booking maintenance could not finish a scan."); }
        } while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task ScanAsync(CancellationToken ct)
    {
        for (var batch = 0; batch < MaxBatchesPerCycle; batch++)
        {
            ct.ThrowIfCancellationRequested();
            await using var scope = scopes.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IBookingMaintenance>();
            var ids = await service.FindDueAsync(cursor, BatchSize, ct);
            if (batch == 0 && ids.Length == 0 && cursor != 0)
                ids = await service.FindDueAsync(0, BatchSize, ct);

            foreach (var id in ids)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var result = await service.ProcessAsync(id, ct);
                    if (!result.IsSuccess)
                        logger.LogWarning("Booking maintenance could not process booking {BookingId} ({Code}).", id, result.Error.Code);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning("Booking maintenance could not process booking {BookingId}.", id);
                }
            }

            cursor = ids.Length == BatchSize ? ids[^1] : 0;
            if (cursor == 0)
                break;
        }
    }
}

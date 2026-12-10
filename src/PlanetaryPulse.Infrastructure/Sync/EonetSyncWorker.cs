using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PlanetaryPulse.Infrastructure.Sync;

public sealed class EonetSyncWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<SyncOptions> options,
    TimeProvider clock,
    ILogger<EonetSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            logger.LogInformation("Sincronização com a EONET desabilitada (Sync:Enabled=false).");
            return;
        }

        using var timer = new PeriodicTimer(options.Value.Interval, clock);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<EventSyncService>().RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Erro inesperado no worker de sincronização");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

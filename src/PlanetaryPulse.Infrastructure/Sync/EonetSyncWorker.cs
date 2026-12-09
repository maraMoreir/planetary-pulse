using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace PlanetaryPulse.Infrastructure.Sync;

/// <summary>Worker que executa um ciclo de sincronização na partida e depois a cada <see cref="SyncOptions.Interval"/>.</summary>
public sealed class EonetSyncWorker(
    IServiceScopeFactory scopes,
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
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<EventSyncService>().RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // O serviço já registra falhas da EONET; isto cobre falhas inesperadas (ex.: banco fora).
                logger.LogError(ex, "Erro inesperado no worker de sincronização");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

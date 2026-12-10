using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlanetaryPulse.Domain;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Infrastructure.Caching;
using PlanetaryPulse.Infrastructure.Eonet;
using PlanetaryPulse.Infrastructure.Impacts;
using PlanetaryPulse.Infrastructure.Observability;
using PlanetaryPulse.Infrastructure.Persistence;

namespace PlanetaryPulse.Infrastructure.Sync;

/// <summary>
/// Ciclo de sincronização: busca eventos abertos e recém-encerrados, normaliza, grava,
/// cruza com as áreas monitoradas, registra o <see cref="SyncRun"/> e invalida o cache.
/// </summary>
public sealed class EventSyncService(
    PulseDbContext dbContext,
    IEonetClient eonetClient,
    ImpactMatcher matcher,
    AlertDispatcher alertDispatcher,
    HybridCache cache,
    PulseMetrics metrics,
    WriteGate writeGate,
    TimeProvider clock,
    IOptions<SyncOptions> options,
    ILogger<EventSyncService> logger)
{
    private const int BatchSize = 200;
    private const int MaxErrorLength = 2000;

    /// <summary>Executa um ciclo; devolve null se outra réplica já estiver sincronizando.</summary>
    public async Task<SyncRun?> RunOnceAsync(CancellationToken ct)
    {
        await using var leadership = await writeGate.TryAcquireSyncLeadershipAsync(ct);
        if (leadership is null)
        {
            logger.LogInformation("Outra instância já está sincronizando com a EONET; ciclo ignorado.");
            return null;
        }

        var stopwatch = Stopwatch.StartNew();
        var run = new SyncRun { StartedAt = Now(), Status = SyncRunStatus.Running };

        try
        {
            var openTask = eonetClient.GetEventsAsync(EonetStatus.Open, days: null, ct);
            var closedTask = eonetClient.GetEventsAsync(EonetStatus.Closed, options.Value.ClosedLookbackDays, ct);
            var sourceEvents = (await openTask).Concat(await closedTask).ToList();
            run.Fetched = sourceEvents.Count;

            var snapshots = Normalize(sourceEvents, run);

            await using (await writeGate.AcquireAsync(ct))
            {
                await UpsertAsync(snapshots, run, ct);
            }

            run.Status = SyncRunStatus.Succeeded;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            run.Status = SyncRunStatus.Failed;
            run.Error = exception.Message.Length > MaxErrorLength ? exception.Message[..MaxErrorLength] : exception.Message;
            logger.LogError(exception, "Falha no ciclo de sincronização da EONET");
            dbContext.ChangeTracker.Clear();
        }

        run.FinishedAt = Now();
        dbContext.SyncRuns.Add(run);
        await dbContext.SaveChangesAsync(CancellationToken.None);

        metrics.SyncCompleted(run.Status == SyncRunStatus.Succeeded, stopwatch.Elapsed);
        if (run.Status == SyncRunStatus.Succeeded)
        {
            await cache.RemoveByTagAsync(CacheTags.AfterSync, CancellationToken.None);
            logger.LogInformation(
                "Sync EONET concluído em {Elapsed}: {Fetched} recebidos, {Created} novos, {Updated} atualizados, {Rejected} descartados, {Matched} novos impactos, {Resolved} impactos resolvidos",
                stopwatch.Elapsed, run.Fetched, run.Created, run.Updated, run.Rejected, run.ImpactsMatched, run.ImpactsResolved);
        }

        return run;
    }

    /// <summary>Normaliza os eventos recebidos. Se o mesmo id vier aberto e encerrado, o encerramento prevalece.</summary>
    private Dictionary<string, EventSnapshot> Normalize(IReadOnlyList<EonetEvent> sourceEvents, SyncRun run)
    {
        var snapshots = new Dictionary<string, EventSnapshot>(sourceEvents.Count);
        foreach (var sourceEvent in sourceEvents)
        {
            switch (EonetNormalizer.Normalize(sourceEvent))
            {
                case EventSnapshot snapshot:
                    if (!snapshots.TryGetValue(snapshot.Id, out var previous) || previous.ClosedAt is null)
                        snapshots[snapshot.Id] = snapshot;
                    break;
                case RejectedEvent rejected:
                    run.Rejected++;
                    metrics.EventRejected();
                    logger.LogWarning("Evento EONET {EventId} descartado: {Reason}", rejected.Id, rejected.Reason);
                    break;
            }
        }

        return snapshots;
    }

    private async Task UpsertAsync(Dictionary<string, EventSnapshot> snapshots, SyncRun run, CancellationToken ct)
    {
        var now = Now();
        var areas = await dbContext.MonitoredAreas.AsNoTracking().ToListAsync(ct);
        var pendingAlerts = new List<ImpactAlert>();

        foreach (var batch in snapshots.Values.Chunk(BatchSize))
        {
            var batchIds = batch.Select(snapshot => snapshot.Id).ToArray();
            var existingEvents = await dbContext.Events
                .Include(naturalEvent => naturalEvent.Geometries)
                .Where(naturalEvent => batchIds.Contains(naturalEvent.Id))
                .AsSplitQuery()
                .ToDictionaryAsync(naturalEvent => naturalEvent.Id, ct);

            foreach (var snapshot in batch)
            {
                NaturalEvent naturalEvent;
                EventChanges changes;
                try
                {
                    if (existingEvents.TryGetValue(snapshot.Id, out var current))
                    {
                        naturalEvent = current;
                        changes = current.Apply(snapshot, now);
                    }
                    else
                    {
                        naturalEvent = NaturalEvent.Create(snapshot, now);
                        dbContext.Events.Add(naturalEvent);
                        changes = EventChanges.Created;
                    }
                }
                catch (DomainException exception)
                {
                    run.Rejected++;
                    metrics.EventRejected();
                    logger.LogWarning("Evento {EventId} rejeitado pelo domínio: {Reason}", snapshot.Id, exception.Message);
                    continue;
                }

                switch (changes)
                {
                    case EventChanges.None:
                        run.Unchanged++;
                        continue;
                    case EventChanges.Created:
                        run.Created++;
                        metrics.EventUpserted("created", naturalEvent.Category.Code);
                        break;
                    default:
                        run.Updated++;
                        metrics.EventUpserted("updated", naturalEvent.Category.Code);
                        break;
                }

                if (changes.AffectsImpacts && areas.Count > 0)
                {
                    var summary = await matcher.EvaluateEventAsync(naturalEvent, areas, ct);
                    run.ImpactsMatched += summary.Matched;
                    run.ImpactsResolved += summary.Resolved;
                }
            }

            await dbContext.SaveChangesAsync(ct);
            dbContext.ChangeTracker.Clear();
            pendingAlerts.AddRange(matcher.TakeNewMatches());
        }

        await alertDispatcher.DispatchAsync(pendingAlerts, ct);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}

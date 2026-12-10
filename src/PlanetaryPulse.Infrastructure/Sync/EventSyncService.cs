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
/// Um ciclo de sincronização: busca eventos abertos e recém-encerrados, normaliza, faz upsert,
/// cruza com as áreas monitoradas, registra o <see cref="SyncRun"/> e invalida o cache.
/// </summary>
public sealed class EventSyncService(
    PulseDbContext db,
    IEonetClient eonet,
    ImpactMatcher matcher,
    AlertDispatcher alerts,
    HybridCache cache,
    PulseMetrics metrics,
    WriteGate gate,
    TimeProvider clock,
    IOptions<SyncOptions> options,
    ILogger<EventSyncService> logger)
{
    /// <summary>Executa um ciclo; devolve null se outra réplica já estiver sincronizando.</summary>
    public async Task<SyncRun?> RunOnceAsync(CancellationToken ct)
    {
        await using var leadership = await gate.TryAcquireSyncLeadershipAsync(ct);
        if (leadership is null)
        {
            logger.LogInformation("Outra instância já está sincronizando com a EONET; ciclo ignorado.");
            return null;
        }

        var stopwatch = Stopwatch.StartNew();
        var run = new SyncRun { StartedAt = Now(), Status = SyncRunStatus.Running };

        try
        {
            var openTask = eonet.GetEventsAsync(EonetStatus.Open, days: null, ct);
            var closedTask = eonet.GetEventsAsync(EonetStatus.Closed, options.Value.ClosedLookbackDays, ct);
            var payload = (await openTask).Concat(await closedTask).ToList();
            run.Fetched = payload.Count;

            var snapshots = new Dictionary<string, EventSnapshot>(payload.Count);
            foreach (var item in payload)
            {
                switch (EonetNormalizer.Normalize(item))
                {
                    case EventSnapshot s:
                        // O mesmo id não deveria vir nas duas listas; se vier, o encerramento prevalece.
                        if (!snapshots.TryGetValue(s.Id, out var prev) || prev.ClosedAt is null) snapshots[s.Id] = s;
                        break;
                    case RejectedEvent r:
                        run.Rejected++;
                        metrics.EventRejected();
                        logger.LogWarning("Evento EONET {EventId} descartado: {Reason}", r.Id, r.Reason);
                        break;
                }
            }

            await using (await gate.AcquireAsync(ct))
            {
                await UpsertAsync(snapshots, run, ct);
            }

            run.Status = SyncRunStatus.Succeeded;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            run.Status = SyncRunStatus.Failed;
            run.Error = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
            logger.LogError(ex, "Falha no ciclo de sincronização da EONET");
            db.ChangeTracker.Clear();
        }

        run.FinishedAt = Now();
        db.SyncRuns.Add(run);
        await db.SaveChangesAsync(CancellationToken.None);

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

    private async Task UpsertAsync(Dictionary<string, EventSnapshot> snapshots, SyncRun run, CancellationToken ct)
    {
        var now = Now();
        var areas = await db.MonitoredAreas.AsNoTracking().ToListAsync(ct);
        var pendingAlerts = new List<ImpactAlert>();

        foreach (var batch in snapshots.Values.Chunk(200))
        {
            var ids = batch.Select(s => s.Id).ToArray();
            var existing = await db.Events
                .Include(e => e.Geometries)
                .Where(e => ids.Contains(e.Id))
                .AsSplitQuery()
                .ToDictionaryAsync(e => e.Id, ct);

            foreach (var snapshot in batch)
            {
                NaturalEvent naturalEvent;
                EventChanges changes;
                try
                {
                    if (existing.TryGetValue(snapshot.Id, out var current))
                    {
                        naturalEvent = current;
                        changes = current.Apply(snapshot, now);
                    }
                    else
                    {
                        naturalEvent = NaturalEvent.Create(snapshot, now);
                        db.Events.Add(naturalEvent);
                        changes = EventChanges.Created;
                    }
                }
                catch (DomainException ex)
                {
                    run.Rejected++;
                    metrics.EventRejected();
                    logger.LogWarning("Evento {EventId} rejeitado pelo domínio: {Reason}", snapshot.Id, ex.Message);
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

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            pendingAlerts.AddRange(matcher.TakeNewMatches());
        }

        // Alertas só depois de persistir, para nunca avisar sobre algo que não foi gravado.
        await alerts.DispatchAsync(pendingAlerts, ct);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}

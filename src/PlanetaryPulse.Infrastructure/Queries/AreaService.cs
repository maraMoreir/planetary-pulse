using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using PlanetaryPulse.Domain.Areas;
using PlanetaryPulse.Domain.Geo;
using PlanetaryPulse.Infrastructure.Caching;
using PlanetaryPulse.Infrastructure.Impacts;
using PlanetaryPulse.Infrastructure.Persistence;
using PlanetaryPulse.Infrastructure.Sync;

namespace PlanetaryPulse.Infrastructure.Queries;

public sealed record CreateAreaCommand(string Name, AreaKind Kind, GeoRadius Region);

public sealed record UpdateAreaCommand(Guid Id, string Name, AreaKind Kind, GeoRadius Region);

/// <summary>Cadastro e consulta de áreas monitoradas e de seus impactos.</summary>
public sealed class AreaService(
    PulseDbContext db,
    ImpactMatcher matcher,
    HybridCache cache,
    WriteGate gate,
    TimeProvider clock)
{
    public async Task<MonitoredAreaDto> CreateAsync(CreateAreaCommand command, CancellationToken ct)
    {
        var area = MonitoredArea.Create(command.Name, command.Kind, command.Region, clock.GetUtcNow().UtcDateTime);
        ImpactMatchSummary summary;

        await using (await gate.AcquireAsync(ct))
        {
            db.MonitoredAreas.Add(area);
            // Cruza a área nova com os eventos já abertos, sem esperar o próximo ciclo do worker.
            summary = await matcher.EvaluateAreaAsync(area, ct);
            await db.SaveChangesAsync(ct);
        }

        matcher.TakeNewMatches(); // quem cadastra está vendo os impactos na tela; alertas ficam para o sync
        await cache.RemoveByTagAsync([CacheTags.Areas, CacheTags.Impacts], ct);
        return ToDto(area, summary.Matched);
    }

    /// <summary>Atualiza a área e, se a região mudou, reavalia os impactos. Null se a área não existir.</summary>
    public async Task<MonitoredAreaDto?> UpdateAsync(UpdateAreaCommand command, CancellationToken ct)
    {
        await using (await gate.AcquireAsync(ct))
        {
            var area = await db.MonitoredAreas.FirstOrDefaultAsync(a => a.Id == command.Id, ct);
            if (area is null) return null;

            if (area.Update(command.Name, command.Kind, command.Region, clock.GetUtcNow().UtcDateTime))
                await matcher.EvaluateAreaAsync(area, ct);
            await db.SaveChangesAsync(ct);
            matcher.TakeNewMatches();

            await cache.RemoveByTagAsync([CacheTags.Areas, CacheTags.Impacts], ct);
            var active = await db.AreaImpactMatches.CountAsync(m => m.AreaId == area.Id && m.IsActive, ct);
            return ToDto(area, active);
        }
    }

    /// <summary>Remove a área e, em cascata, as correspondências dela. Devolve false se não existir.</summary>
    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        int removed;
        await using (await gate.AcquireAsync(ct))
        {
            await db.AreaImpactMatches.Where(m => m.AreaId == id).ExecuteDeleteAsync(ct);
            removed = await db.MonitoredAreas.Where(a => a.Id == id).ExecuteDeleteAsync(ct);
        }

        if (removed > 0) await cache.RemoveByTagAsync([CacheTags.Areas, CacheTags.Impacts], ct);
        return removed > 0;
    }

    public ValueTask<IReadOnlyList<MonitoredAreaDto>> ListAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync("areas:v1", async token =>
        {
            var rows = await db.MonitoredAreas.AsNoTracking()
                .OrderBy(a => a.Name).ThenBy(a => a.Id)
                .Select(a => new
                {
                    Area = a,
                    Active = db.AreaImpactMatches.Count(m => m.AreaId == a.Id && m.IsActive),
                })
                .ToListAsync(token);
            IReadOnlyList<MonitoredAreaDto> result = [.. rows.Select(r => ToDto(r.Area, r.Active))];
            return result;
        }, EventQueries.EntryOptions, [CacheTags.Areas, CacheTags.Impacts], ct);

    public ValueTask<AreaImpactsDto?> GetImpactsAsync(Guid areaId, CancellationToken ct) =>
        cache.GetOrCreateAsync($"area-impacts:v1:{areaId}", async token =>
        {
            var area = await db.MonitoredAreas.AsNoTracking().FirstOrDefaultAsync(a => a.Id == areaId, token);
            if (area is null) return null;

            var rows = await (
                    from m in db.AreaImpactMatches.AsNoTracking()
                    join e in db.Events.AsNoTracking() on m.EventId equals e.Id
                    where m.AreaId == areaId && m.IsActive
                    select new
                    {
                        m.DistanceKm, m.Severity, m.FirstMatchedAt, m.LastEvaluatedAt,
                        Row = new SummaryRow(e.Id, e.Title, e.Category, e.Status, e.ClosedAt, e.FirstObservedAt, e.LastObservedAt,
                            e.LatestLatitude, e.LatestLongitude, e.LatestMagnitudeValue, e.LatestMagnitudeUnit),
                    })
                .ToListAsync(token);

            var impacts = rows
                .OrderByDescending(r => r.Severity).ThenBy(r => r.DistanceKm)
                .Select(r => new AreaImpactDto(r.Row.ToDto(r.DistanceKm), r.DistanceKm, r.Severity, r.FirstMatchedAt, r.LastEvaluatedAt))
                .ToList();

            return (AreaImpactsDto?)new AreaImpactsDto(ToDto(area, impacts.Count), impacts);
        }, EventQueries.EntryOptions, [CacheTags.Areas, CacheTags.Impacts], ct);

    private static MonitoredAreaDto ToDto(MonitoredArea a, int activeImpacts) =>
        new(a.Id, a.Name, a.Kind, new CoordinateDto(a.CenterLatitude, a.CenterLongitude), a.RadiusKm, a.CreatedAt, activeImpacts);
}

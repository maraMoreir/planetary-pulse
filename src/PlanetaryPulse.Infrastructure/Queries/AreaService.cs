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

public sealed class AreaService(
    PulseDbContext dbContext,
    ImpactMatcher matcher,
    HybridCache cache,
    WriteGate writeGate,
    TimeProvider clock)
{
    private static readonly string[] AffectedCacheTags = [CacheTags.Areas, CacheTags.Impacts];

    public async Task<MonitoredAreaDto> CreateAsync(CreateAreaCommand command, CancellationToken ct)
    {
        var area = MonitoredArea.Create(command.Name, command.Kind, command.Region, clock.GetUtcNow().UtcDateTime);
        ImpactMatchSummary summary;

        await using (await writeGate.AcquireAsync(ct))
        {
            dbContext.MonitoredAreas.Add(area);
            summary = await matcher.EvaluateAreaAsync(area, ct);
            await dbContext.SaveChangesAsync(ct);
        }

        DiscardAlertsForInteractiveChange();
        await cache.RemoveByTagAsync(AffectedCacheTags, ct);
        return ToDto(area, summary.Matched);
    }

    /// <summary>Atualiza a área e reavalia os impactos quando a região muda. Devolve null se a área não existir.</summary>
    public async Task<MonitoredAreaDto?> UpdateAsync(UpdateAreaCommand command, CancellationToken ct)
    {
        await using (await writeGate.AcquireAsync(ct))
        {
            var area = await dbContext.MonitoredAreas.FirstOrDefaultAsync(storedArea => storedArea.Id == command.Id, ct);
            if (area is null)
                return null;

            var regionChanged = area.Update(command.Name, command.Kind, command.Region, clock.GetUtcNow().UtcDateTime);
            if (regionChanged)
                await matcher.EvaluateAreaAsync(area, ct);

            await dbContext.SaveChangesAsync(ct);
            DiscardAlertsForInteractiveChange();
            await cache.RemoveByTagAsync(AffectedCacheTags, ct);

            var activeImpacts = await dbContext.AreaImpactMatches.CountAsync(match => match.AreaId == area.Id && match.IsActive, ct);
            return ToDto(area, activeImpacts);
        }
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        int removedCount;
        await using (await writeGate.AcquireAsync(ct))
        {
            await dbContext.AreaImpactMatches.Where(match => match.AreaId == id).ExecuteDeleteAsync(ct);
            removedCount = await dbContext.MonitoredAreas.Where(area => area.Id == id).ExecuteDeleteAsync(ct);
        }

        if (removedCount == 0)
            return false;

        await cache.RemoveByTagAsync(AffectedCacheTags, ct);
        return true;
    }

    public ValueTask<IReadOnlyList<MonitoredAreaDto>> ListAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync("areas:v1", async cancellationToken => await ListUncachedAsync(cancellationToken),
            EventQueries.EntryOptions, AffectedCacheTags, ct);

    public ValueTask<AreaImpactsDto?> GetImpactsAsync(Guid areaId, CancellationToken ct) =>
        cache.GetOrCreateAsync($"area-impacts:v1:{areaId}", async cancellationToken => await GetImpactsUncachedAsync(areaId, cancellationToken),
            EventQueries.EntryOptions, AffectedCacheTags, ct);

    private async Task<IReadOnlyList<MonitoredAreaDto>> ListUncachedAsync(CancellationToken ct)
    {
        var rows = await dbContext.MonitoredAreas.AsNoTracking()
            .OrderBy(area => area.Name)
            .ThenBy(area => area.Id)
            .Select(area => new
            {
                Area = area,
                ActiveImpacts = dbContext.AreaImpactMatches.Count(match => match.AreaId == area.Id && match.IsActive),
            })
            .ToListAsync(ct);

        return [.. rows.Select(row => ToDto(row.Area, row.ActiveImpacts))];
    }

    private async Task<AreaImpactsDto?> GetImpactsUncachedAsync(Guid areaId, CancellationToken ct)
    {
        var area = await dbContext.MonitoredAreas.AsNoTracking().FirstOrDefaultAsync(storedArea => storedArea.Id == areaId, ct);
        if (area is null)
            return null;

        var rows = await (
                from match in dbContext.AreaImpactMatches.AsNoTracking()
                join naturalEvent in dbContext.Events.AsNoTracking() on match.EventId equals naturalEvent.Id
                where match.AreaId == areaId && match.IsActive
                select new
                {
                    match.DistanceKm,
                    match.Severity,
                    match.FirstMatchedAt,
                    match.LastEvaluatedAt,
                    Summary = new SummaryRow(naturalEvent.Id, naturalEvent.Title, naturalEvent.Category, naturalEvent.Status,
                        naturalEvent.ClosedAt, naturalEvent.FirstObservedAt, naturalEvent.LastObservedAt, naturalEvent.LatestLatitude,
                        naturalEvent.LatestLongitude, naturalEvent.LatestMagnitudeValue, naturalEvent.LatestMagnitudeUnit),
                })
            .ToListAsync(ct);

        var impacts = rows
            .OrderByDescending(row => row.Severity)
            .ThenBy(row => row.DistanceKm)
            .Select(row => new AreaImpactDto(row.Summary.ToDto(row.DistanceKm), row.DistanceKm, row.Severity, row.FirstMatchedAt, row.LastEvaluatedAt))
            .ToList();

        return new AreaImpactsDto(ToDto(area, impacts.Count), impacts);
    }

    /// <summary>
    /// Quem cadastra ou edita a área já vê os impactos na tela; os alertas por webhook ficam só para a sincronização.
    /// </summary>
    private void DiscardAlertsForInteractiveChange() => matcher.TakeNewMatches();

    private static MonitoredAreaDto ToDto(MonitoredArea area, int activeImpacts) =>
        new(area.Id, area.Name, area.Kind, new CoordinateDto(area.CenterLatitude, area.CenterLongitude), area.RadiusKm, area.CreatedAt, activeImpacts);
}

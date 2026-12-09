using Microsoft.EntityFrameworkCore;
using PlanetaryPulse.Domain.Areas;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Impacts;
using PlanetaryPulse.Infrastructure.Observability;
using PlanetaryPulse.Infrastructure.Persistence;

namespace PlanetaryPulse.Infrastructure.Impacts;

public sealed record ImpactMatchSummary(int Matched, int Refreshed, int Resolved)
{
    public static ImpactMatchSummary operator +(ImpactMatchSummary a, ImpactMatchSummary b) =>
        new(a.Matched + b.Matched, a.Refreshed + b.Refreshed, a.Resolved + b.Resolved);

    public static readonly ImpactMatchSummary Empty = new(0, 0, 0);
}

/// <summary>
/// Aplica o <see cref="ImpactAssessor"/> e persiste as correspondências. Não chama SaveChanges:
/// quem orquestra (sync ou cadastro de área) decide a transação.
/// </summary>
public sealed class ImpactMatcher(PulseDbContext db, PulseMetrics metrics, TimeProvider clock)
{
    /// <summary>Reavalia um evento contra todas as áreas (usado a cada evento novo/alterado).</summary>
    public async Task<ImpactMatchSummary> EvaluateEventAsync(NaturalEvent naturalEvent, IReadOnlyList<MonitoredArea> areas, CancellationToken ct)
    {
        var existing = await db.AreaImpactMatches.Where(m => m.EventId == naturalEvent.Id).ToDictionaryAsync(m => m.AreaId, ct);
        var summary = ImpactMatchSummary.Empty;
        foreach (var area in areas)
            summary += Apply(area, naturalEvent, existing.GetValueOrDefault(area.Id));
        return summary;
    }

    /// <summary>Avalia uma área recém-cadastrada contra os eventos abertos (com pré-filtro espacial no banco).</summary>
    public async Task<ImpactMatchSummary> EvaluateAreaAsync(MonitoredArea area, CancellationToken ct)
    {
        var region = area.Region;
        var alertBox = new Domain.Geo.GeoRadius(region.Center,
            Math.Min(region.RadiusKm * (1 + ImpactAssessor.ProximityBufferRatio), Domain.Geo.GeoRadius.MaxRadiusKm)).ToBoundingBox();

        var candidates = await db.Events
            .Include(e => e.Geometries)
            .Where(e => e.Status == EventStatus.Open)
            .WhereExtentIntersects(alertBox)
            .AsSplitQuery()
            .ToListAsync(ct);

        var summary = ImpactMatchSummary.Empty;
        foreach (var e in candidates) summary += Apply(area, e, existing: null);
        return summary;
    }

    private ImpactMatchSummary Apply(MonitoredArea area, NaturalEvent naturalEvent, AreaImpactMatch? existing)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var assessment = ImpactAssessor.Assess(naturalEvent, area);

        switch (assessment, existing)
        {
            case ({ } a, null):
                db.AreaImpactMatches.Add(AreaImpactMatch.Create(area.Id, naturalEvent.Id, a, now));
                metrics.ImpactMatched(a.Severity);
                return new(1, 0, 0);
            case ({ } a, { IsActive: false } m):
                m.Refresh(a, now);
                metrics.ImpactMatched(a.Severity);
                return new(1, 0, 0);
            case ({ } a, { } m):
                m.Refresh(a, now);
                return new(0, 1, 0);
            case (null, { IsActive: true } m):
                m.Resolve(now);
                return new(0, 0, 1);
            default:
                return ImpactMatchSummary.Empty;
        }
    }
}

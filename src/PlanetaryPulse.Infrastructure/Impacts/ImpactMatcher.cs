using Microsoft.EntityFrameworkCore;
using PlanetaryPulse.Domain.Areas;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;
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

/// <summary>Novo impacto detectado (ou reativado), candidato a virar alerta.</summary>
public sealed record ImpactAlert(
    Guid AreaId, string AreaName, string EventId, string EventTitle, string Category,
    ImpactSeverity Severity, double DistanceKm, DateTime DetectedAt);

/// <summary>
/// Aplica o <see cref="ImpactAssessor"/> e persiste as correspondências. Não chama SaveChanges:
/// quem orquestra (sync ou cadastro/edição de área) decide a transação.
/// </summary>
public sealed class ImpactMatcher(PulseDbContext db, PulseMetrics metrics, TimeProvider clock)
{
    private readonly List<ImpactAlert> _newMatches = [];

    /// <summary>Impactos novos desde a última chamada (e limpa a lista).</summary>
    public IReadOnlyList<ImpactAlert> TakeNewMatches()
    {
        var copy = _newMatches.ToArray();
        _newMatches.Clear();
        return copy;
    }

    /// <summary>Reavalia um evento contra todas as áreas (usado a cada evento novo/alterado).</summary>
    public async Task<ImpactMatchSummary> EvaluateEventAsync(NaturalEvent naturalEvent, IReadOnlyList<MonitoredArea> areas, CancellationToken ct)
    {
        var existing = await db.AreaImpactMatches.Where(m => m.EventId == naturalEvent.Id).ToDictionaryAsync(m => m.AreaId, ct);
        var summary = ImpactMatchSummary.Empty;
        foreach (var area in areas)
            summary += Apply(area, naturalEvent, existing.GetValueOrDefault(area.Id));
        return summary;
    }

    /// <summary>
    /// Avalia uma área (nova ou editada) contra os eventos abertos, com pré-filtro espacial no banco.
    /// Correspondências que deixaram de valer são resolvidas.
    /// </summary>
    public async Task<ImpactMatchSummary> EvaluateAreaAsync(MonitoredArea area, CancellationToken ct)
    {
        var region = area.Region;
        var alertBox = new GeoRadius(region.Center,
            Math.Min(region.RadiusKm * (1 + ImpactAssessor.ProximityBufferRatio), GeoRadius.MaxRadiusKm)).ToBoundingBox();

        var existing = await db.AreaImpactMatches.Where(m => m.AreaId == area.Id).ToDictionaryAsync(m => m.EventId, ct);
        var existingIds = existing.Keys.ToArray();

        var nearby = await db.Events
            .Include(e => e.Geometries)
            .Where(e => e.Status == EventStatus.Open)
            .WhereExtentIntersects(alertBox)
            .AsSplitQuery()
            .ToListAsync(ct);

        var nearbyIds = nearby.Select(e => e.Id).ToHashSet();
        var previous = existingIds.Length == 0
            ? []
            : await db.Events.Include(e => e.Geometries).Where(e => existingIds.Contains(e.Id) && !nearbyIds.Contains(e.Id)).AsSplitQuery().ToListAsync(ct);

        var summary = ImpactMatchSummary.Empty;
        foreach (var e in nearby.Concat(previous)) summary += Apply(area, e, existing.GetValueOrDefault(e.Id));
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
                return NewMatch(area, naturalEvent, a, now);
            case ({ } a, { IsActive: false } m):
                m.Refresh(a, now);
                return NewMatch(area, naturalEvent, a, now);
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

    private ImpactMatchSummary NewMatch(MonitoredArea area, NaturalEvent e, ImpactAssessment a, DateTime now)
    {
        metrics.ImpactMatched(a.Severity);
        _newMatches.Add(new ImpactAlert(area.Id, area.Name, e.Id, e.Title, e.Category.Code, a.Severity, Math.Round(a.DistanceKm, 1), now));
        return new(1, 0, 0);
    }
}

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
    public static readonly ImpactMatchSummary Empty = new(0, 0, 0);
    public static readonly ImpactMatchSummary OneMatched = new(1, 0, 0);
    public static readonly ImpactMatchSummary OneRefreshed = new(0, 1, 0);
    public static readonly ImpactMatchSummary OneResolved = new(0, 0, 1);

    public static ImpactMatchSummary operator +(ImpactMatchSummary left, ImpactMatchSummary right) =>
        new(left.Matched + right.Matched, left.Refreshed + right.Refreshed, left.Resolved + right.Resolved);
}

public sealed record ImpactAlert(
    Guid AreaId, string AreaName, string EventId, string EventTitle, string Category,
    ImpactSeverity Severity, double DistanceKm, DateTime DetectedAt);

/// <summary>
/// Aplica o <see cref="ImpactAssessor"/> e registra as correspondências no contexto.
/// Não chama SaveChanges: quem orquestra (sync ou cadastro de área) decide a transação.
/// </summary>
public sealed class ImpactMatcher(PulseDbContext dbContext, PulseMetrics metrics, TimeProvider clock)
{
    private readonly List<ImpactAlert> _newMatches = [];

    /// <summary>Devolve os impactos novos desde a última chamada e limpa a lista.</summary>
    public IReadOnlyList<ImpactAlert> TakeNewMatches()
    {
        var newMatches = _newMatches.ToArray();
        _newMatches.Clear();
        return newMatches;
    }

    public async Task<ImpactMatchSummary> EvaluateEventAsync(NaturalEvent naturalEvent, IReadOnlyList<MonitoredArea> areas, CancellationToken ct)
    {
        var matchesByArea = await dbContext.AreaImpactMatches
            .Where(match => match.EventId == naturalEvent.Id)
            .ToDictionaryAsync(match => match.AreaId, ct);

        var summary = ImpactMatchSummary.Empty;
        foreach (var area in areas)
            summary += Apply(area, naturalEvent, matchesByArea.GetValueOrDefault(area.Id));

        return summary;
    }

    /// <summary>
    /// Avalia uma área nova ou editada contra os eventos abertos próximos e resolve
    /// as correspondências que deixaram de valer.
    /// </summary>
    public async Task<ImpactMatchSummary> EvaluateAreaAsync(MonitoredArea area, CancellationToken ct)
    {
        var region = area.Region;
        var alertRadiusKm = Math.Min(region.RadiusKm * (1 + ImpactAssessor.ProximityBufferRatio), GeoRadius.MaxRadiusKm);
        var alertBox = new GeoRadius(region.Center, alertRadiusKm).ToBoundingBox();

        var matchesByEvent = await dbContext.AreaImpactMatches
            .Where(match => match.AreaId == area.Id)
            .ToDictionaryAsync(match => match.EventId, ct);
        var matchedEventIds = matchesByEvent.Keys.ToArray();

        var nearbyEvents = await dbContext.Events
            .Include(naturalEvent => naturalEvent.Geometries)
            .Where(naturalEvent => naturalEvent.Status == EventStatus.Open)
            .WhereExtentIntersects(alertBox)
            .AsSplitQuery()
            .ToListAsync(ct);

        var nearbyEventIds = nearbyEvents.Select(naturalEvent => naturalEvent.Id).ToHashSet();
        var previouslyMatchedEvents = matchedEventIds.Length == 0
            ? []
            : await dbContext.Events
                .Include(naturalEvent => naturalEvent.Geometries)
                .Where(naturalEvent => matchedEventIds.Contains(naturalEvent.Id) && !nearbyEventIds.Contains(naturalEvent.Id))
                .AsSplitQuery()
                .ToListAsync(ct);

        var summary = ImpactMatchSummary.Empty;
        foreach (var naturalEvent in nearbyEvents.Concat(previouslyMatchedEvents))
            summary += Apply(area, naturalEvent, matchesByEvent.GetValueOrDefault(naturalEvent.Id));

        return summary;
    }

    private ImpactMatchSummary Apply(MonitoredArea area, NaturalEvent naturalEvent, AreaImpactMatch? existingMatch)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var assessment = ImpactAssessor.Assess(naturalEvent, area);

        switch (assessment, existingMatch)
        {
            case ({ } newAssessment, null):
                dbContext.AreaImpactMatches.Add(AreaImpactMatch.Create(area.Id, naturalEvent.Id, newAssessment, now));
                return RegisterNewMatch(area, naturalEvent, newAssessment, now);
            case ({ } newAssessment, { IsActive: false } inactiveMatch):
                inactiveMatch.Refresh(newAssessment, now);
                return RegisterNewMatch(area, naturalEvent, newAssessment, now);
            case ({ } newAssessment, { } activeMatch):
                activeMatch.Refresh(newAssessment, now);
                return ImpactMatchSummary.OneRefreshed;
            case (null, { IsActive: true } activeMatch):
                activeMatch.Resolve(now);
                return ImpactMatchSummary.OneResolved;
            default:
                return ImpactMatchSummary.Empty;
        }
    }

    private ImpactMatchSummary RegisterNewMatch(MonitoredArea area, NaturalEvent naturalEvent, ImpactAssessment assessment, DateTime now)
    {
        metrics.ImpactMatched(assessment.Severity);
        _newMatches.Add(new ImpactAlert(
            area.Id, area.Name, naturalEvent.Id, naturalEvent.Title, naturalEvent.Category.Code,
            assessment.Severity, Math.Round(assessment.DistanceKm, 1), now));
        return ImpactMatchSummary.OneMatched;
    }
}

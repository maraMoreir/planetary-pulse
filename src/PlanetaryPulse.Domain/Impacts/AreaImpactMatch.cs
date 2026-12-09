namespace PlanetaryPulse.Domain.Impacts;

/// <summary>Correspondência entre um evento e uma área monitorada, com distância e severidade.</summary>
public sealed class AreaImpactMatch
{
    public Guid Id { get; private set; }
    public Guid AreaId { get; private set; }
    public string EventId { get; private set; } = null!;
    public double DistanceKm { get; private set; }
    public ImpactSeverity Severity { get; private set; }
    public bool IsActive { get; private set; }
    public DateTime FirstMatchedAt { get; private set; }
    public DateTime LastEvaluatedAt { get; private set; }
    public DateTime? ResolvedAt { get; private set; }

    private AreaImpactMatch() { }

    public static AreaImpactMatch Create(Guid areaId, string eventId, ImpactAssessment assessment, DateTime now) => new()
    {
        Id = Guid.CreateVersion7(),
        AreaId = areaId,
        EventId = eventId,
        DistanceKm = Math.Round(assessment.DistanceKm, 3),
        Severity = assessment.Severity,
        IsActive = true,
        FirstMatchedAt = now,
        LastEvaluatedAt = now,
    };

    public void Refresh(ImpactAssessment assessment, DateTime now)
    {
        DistanceKm = Math.Round(assessment.DistanceKm, 3);
        Severity = assessment.Severity;
        LastEvaluatedAt = now;
        if (!IsActive)
        {
            IsActive = true;
            ResolvedAt = null;
        }
    }

    public void Resolve(DateTime now)
    {
        if (!IsActive) return;
        IsActive = false;
        ResolvedAt = now;
        LastEvaluatedAt = now;
    }
}

using PlanetaryPulse.Domain.Areas;
using PlanetaryPulse.Domain.Events;

namespace PlanetaryPulse.Domain.Impacts;

public sealed record ImpactAssessment(double DistanceKm, ImpactSeverity Severity);

/// <summary>
/// Regra de cruzamento espacial evento × área.
/// <list type="bullet">
/// <item>Dentro do raio: severidade pela proximidade relativa ao centro (≤25% Crítica, ≤50% Alta, senão Moderada).</item>
/// <item>Na faixa de alerta (até raio × (1 + buffer)): Baixa.</item>
/// <item>Magnitude alta (ex.: furacão ≥ 64 kts, incêndio ≥ 10.000 acres) sobe um nível.</item>
/// <item>Eventos encerrados não geram impacto.</item>
/// </list>
/// </summary>
public static class ImpactAssessor
{
    public const double ProximityBufferRatio = 0.5;

    public static ImpactAssessment? Assess(NaturalEvent naturalEvent, MonitoredArea area)
    {
        if (naturalEvent.Status != EventStatus.Open) return null;

        var region = area.Region;
        var distance = naturalEvent.LatestGeometry.Shape.DistanceKmFrom(region.Center);
        var alertRadius = region.RadiusKm * (1 + ProximityBufferRatio);
        if (distance > alertRadius) return null;

        var ratio = distance / region.RadiusKm;
        var severity = ratio switch
        {
            <= 0.25 => ImpactSeverity.Critical,
            <= 0.5 => ImpactSeverity.High,
            <= 1 => ImpactSeverity.Moderate,
            _ => ImpactSeverity.Low,
        };

        if (IsHighMagnitude(naturalEvent) && severity < ImpactSeverity.Critical) severity++;

        return new ImpactAssessment(distance, severity);
    }

    private static bool IsHighMagnitude(NaturalEvent e) => (e.LatestMagnitudeValue, e.LatestMagnitudeUnit?.ToLowerInvariant()) switch
    {
        (>= 64, "kts") => true,     // categoria 1+ na escala Saffir-Simpson
        (>= 10_000, "acres") => true,
        _ => false,
    };
}

using PlanetaryPulse.Domain.Areas;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;
using PlanetaryPulse.Domain.Impacts;
using static PlanetaryPulse.Tests.Domain.NaturalEventTests;

namespace PlanetaryPulse.Tests.Domain;

public class ImpactAssessorTests
{
    private static readonly DateTime T0 = new(2026, 10, 7, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    private static MonitoredArea Area(double radiusKm) =>
        MonitoredArea.Create("Área teste", AreaKind.Facility, new GeoRadius(new GeoCoordinate(0, 0), radiusKm), Now);

    private static NaturalEvent StormAt(double latitude, double? kts = 40) =>
        NaturalEvent.Create(Storm(null, Point(T0, latitude, 0, kts)), Now);

    [Theory]
    [InlineData(0.2, ImpactSeverity.Critical)]
    [InlineData(0.4, ImpactSeverity.High)]
    [InlineData(0.8, ImpactSeverity.Moderate)]
    [InlineData(1.2, ImpactSeverity.Low)]
    public void Severidade_pela_proximidade_relativa_ao_raio(double latitude, ImpactSeverity expected)
    {
        var assessment = ImpactAssessor.Assess(StormAt(latitude), Area(100));
        Assert.NotNull(assessment);
        Assert.Equal(expected, assessment.Severity);
        Assert.Equal(latitude * 111.2, assessment.DistanceKm, 0);
    }

    [Fact]
    public void Fora_da_faixa_de_alerta_nao_ha_impacto() => Assert.Null(ImpactAssessor.Assess(StormAt(1.5), Area(100)));

    [Fact]
    public void Furacao_sobe_um_nivel_de_severidade()
    {
        Assert.Equal(ImpactSeverity.High, ImpactAssessor.Assess(StormAt(0.8, kts: 90), Area(100))!.Severity);
        Assert.Equal(ImpactSeverity.Critical, ImpactAssessor.Assess(StormAt(0.1, kts: 120), Area(100))!.Severity);
    }

    [Fact]
    public void Evento_encerrado_nao_gera_impacto()
    {
        var closedStorm = NaturalEvent.Create(Storm(T0.AddDays(1), Point(T0, 0, 0, 40)), Now);
        Assert.Equal(EventStatus.Closed, closedStorm.Status);
        Assert.Null(ImpactAssessor.Assess(closedStorm, Area(100)));
    }

    [Fact]
    public void Area_dentro_de_poligono_tem_distancia_zero_e_severidade_critica()
    {
        var polygon = GeoShape.Polygon([new(-1, -1), new(-1, 1), new(1, 1), new(1, -1)]);
        var flood = NaturalEvent.Create(
            Storm() with { Category = EventCategory.Floods, Geometries = [new GeometrySnapshot(T0, polygon, null, null)] }, Now);

        var assessment = ImpactAssessor.Assess(flood, Area(10));
        Assert.Equal(0, assessment!.DistanceKm);
        Assert.Equal(ImpactSeverity.Critical, assessment.Severity);
    }

    [Fact]
    public void Match_resolve_e_reativa()
    {
        var match = AreaImpactMatch.Create(Guid.NewGuid(), "EONET_1", new ImpactAssessment(10, ImpactSeverity.High), Now);
        match.Resolve(Now.AddHours(1));
        Assert.False(match.IsActive);
        Assert.NotNull(match.ResolvedAt);

        match.Refresh(new ImpactAssessment(5, ImpactSeverity.Critical), Now.AddHours(2));
        Assert.True(match.IsActive);
        Assert.Null(match.ResolvedAt);
        Assert.Equal(ImpactSeverity.Critical, match.Severity);
    }
}

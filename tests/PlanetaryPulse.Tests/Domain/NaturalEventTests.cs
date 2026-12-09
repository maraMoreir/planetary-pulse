using PlanetaryPulse.Domain;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Tests.Domain;

public class NaturalEventTests
{
    private static readonly DateTime T0 = new(2026, 10, 7, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    internal static EventSnapshot Storm(DateTime? closedAt = null, params GeometrySnapshot[] geometries) => new(
        "EONET_1", "Hurricane Test", null, "https://example.test/EONET_1", EventCategory.SevereStorms, "severeStorms",
        closedAt, [new EventSource("NOAA_NHC", "https://www.nhc.noaa.gov/")],
        geometries.Length > 0 ? geometries : [Point(T0, 22.0, -94.1, 35)]);

    internal static GeometrySnapshot Point(DateTime at, double lat, double lon, double? kts = null) =>
        new(at, GeoShape.Point(new GeoCoordinate(lat, lon)), kts, kts is null ? null : "kts");

    [Fact]
    public void Create_preenche_colunas_derivadas_e_historico()
    {
        var e = NaturalEvent.Create(Storm(null, Point(T0, 22.0, -94.1, 35), Point(T0.AddDays(1), 23.3, -91.2, 70)), Now);

        Assert.Equal(EventStatus.Open, e.Status);
        Assert.Equal(T0, e.FirstObservedAt);
        Assert.Equal(T0.AddDays(1), e.LastObservedAt);
        Assert.Equal(23.3, e.LatestLatitude);
        Assert.Equal(-91.2, e.LatestLongitude);
        Assert.Equal(70, e.LatestMagnitudeValue);
        Assert.Single(e.History, h => h.Kind == EventUpdateKind.Created);
    }

    [Fact]
    public void Snapshot_identico_nao_gera_mudancas()
    {
        var e = NaturalEvent.Create(Storm(), Now);
        Assert.Equal(EventChanges.None, e.Apply(Storm(), Now.AddMinutes(15)));
        Assert.Single(e.History);
    }

    [Fact]
    public void Nova_geometria_com_magnitude_maior_registra_geometria_e_magnitude()
    {
        var e = NaturalEvent.Create(Storm(), Now);

        var changes = e.Apply(Storm(null, Point(T0, 22.0, -94.1, 35), Point(T0.AddHours(6), 22.5, -93.0, 65)), Now.AddMinutes(15));

        Assert.True(changes.HasFlag(EventChanges.GeometryChanged));
        Assert.True(changes.HasFlag(EventChanges.MagnitudeChanged));
        Assert.True(changes.AffectsImpacts);
        Assert.Equal(2, e.Geometries.Count);
        Assert.Equal(65, e.LatestMagnitudeValue);
        Assert.Contains(e.History, h => h.Kind == EventUpdateKind.GeometryAdded);
        Assert.Contains(e.History, h => h.Kind == EventUpdateKind.MagnitudeChanged && h.Description.Contains("35 kts → 65 kts"));
    }

    [Fact]
    public void Encerramento_e_reabertura_sao_registrados()
    {
        var e = NaturalEvent.Create(Storm(), Now);

        var closed = e.Apply(Storm(T0.AddDays(3)), Now.AddHours(1));
        Assert.Equal(EventChanges.Closed, closed);
        Assert.Equal(EventStatus.Closed, e.Status);
        Assert.Equal(T0.AddDays(3), e.ClosedAt);

        var reopened = e.Apply(Storm(), Now.AddHours(2));
        Assert.Equal(EventChanges.Reopened, reopened);
        Assert.Equal(EventStatus.Open, e.Status);
        Assert.Null(e.ClosedAt);
    }

    [Fact]
    public void Mudanca_apenas_de_titulo_nao_afeta_impactos()
    {
        var e = NaturalEvent.Create(Storm(), Now);
        var changes = e.Apply(Storm() with { Title = "Hurricane Renamed" }, Now.AddHours(1));

        Assert.Equal(EventChanges.DetailsChanged, changes);
        Assert.False(changes.AffectsImpacts);
        Assert.Equal("Hurricane Renamed", e.Title);
    }

    [Theory]
    [InlineData("Hurricane Test  ", "  descrição com espaços ")]
    [InlineData("Hurricane Test", "")]
    public void Texto_com_espacos_nao_conta_como_mudanca(string title, string description)
    {
        var e = NaturalEvent.Create(Storm() with { Title = title, Description = description }, Now);
        Assert.Equal(EventChanges.None, e.Apply(Storm() with { Title = title, Description = description }, Now.AddHours(1)));
    }

    [Fact]
    public void Evento_sem_geometria_e_rejeitado() =>
        Assert.Throws<DomainException>(() => NaturalEvent.Create(Storm() with { Geometries = [] }, Now));

    [Theory]
    [InlineData("wildfires", "wildfires")]
    [InlineData("severeStorms", "severe-storms")]
    [InlineData("seaLakeIce", "ice-snow")]
    [InlineData("snow", "ice-snow")]
    [InlineData("floods", "floods")]
    [InlineData("volcanoes", "volcanoes")]
    [InlineData("algoNovo", "other")]
    [InlineData(null, "other")]
    public void Categorias_da_eonet_sao_normalizadas(string? eonetId, string expected) =>
        Assert.Equal(expected, EventCategory.FromEonetId(eonetId).Code);
}

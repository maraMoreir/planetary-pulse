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

    internal static GeometrySnapshot Point(DateTime observedAt, double latitude, double longitude, double? kts = null) =>
        new(observedAt, GeoShape.Point(new GeoCoordinate(latitude, longitude)), kts, kts is null ? null : "kts");

    [Fact]
    public void Create_preenche_colunas_derivadas_e_historico()
    {
        var naturalEvent = NaturalEvent.Create(Storm(null, Point(T0, 22.0, -94.1, 35), Point(T0.AddDays(1), 23.3, -91.2, 70)), Now);

        Assert.Equal(EventStatus.Open, naturalEvent.Status);
        Assert.Equal(T0, naturalEvent.FirstObservedAt);
        Assert.Equal(T0.AddDays(1), naturalEvent.LastObservedAt);
        Assert.Equal(23.3, naturalEvent.LatestLatitude);
        Assert.Equal(-91.2, naturalEvent.LatestLongitude);
        Assert.Equal(70, naturalEvent.LatestMagnitudeValue);
        Assert.Single(naturalEvent.History, update => update.Kind == EventUpdateKind.Created);
    }

    [Fact]
    public void Snapshot_identico_nao_gera_mudancas()
    {
        var naturalEvent = NaturalEvent.Create(Storm(), Now);
        Assert.Equal(EventChanges.None, naturalEvent.Apply(Storm(), Now.AddMinutes(15)));
        Assert.Single(naturalEvent.History);
    }

    [Fact]
    public void Nova_geometria_com_magnitude_maior_registra_geometria_e_magnitude()
    {
        var naturalEvent = NaturalEvent.Create(Storm(), Now);

        var changes = naturalEvent.Apply(Storm(null, Point(T0, 22.0, -94.1, 35), Point(T0.AddHours(6), 22.5, -93.0, 65)), Now.AddMinutes(15));

        Assert.True(changes.HasFlag(EventChanges.GeometryChanged));
        Assert.True(changes.HasFlag(EventChanges.MagnitudeChanged));
        Assert.True(changes.AffectsImpacts);
        Assert.Equal(2, naturalEvent.Geometries.Count);
        Assert.Equal(65, naturalEvent.LatestMagnitudeValue);
        Assert.Contains(naturalEvent.History, update => update.Kind == EventUpdateKind.GeometryAdded);
        Assert.Contains(naturalEvent.History, update => update.Kind == EventUpdateKind.MagnitudeChanged && update.Description.Contains("35 kts → 65 kts"));
    }

    [Fact]
    public void Encerramento_e_reabertura_sao_registrados()
    {
        var naturalEvent = NaturalEvent.Create(Storm(), Now);

        var closed = naturalEvent.Apply(Storm(T0.AddDays(3)), Now.AddHours(1));
        Assert.Equal(EventChanges.Closed, closed);
        Assert.Equal(EventStatus.Closed, naturalEvent.Status);
        Assert.Equal(T0.AddDays(3), naturalEvent.ClosedAt);

        var reopened = naturalEvent.Apply(Storm(), Now.AddHours(2));
        Assert.Equal(EventChanges.Reopened, reopened);
        Assert.Equal(EventStatus.Open, naturalEvent.Status);
        Assert.Null(naturalEvent.ClosedAt);
    }

    [Fact]
    public void Mudanca_apenas_de_titulo_nao_afeta_impactos()
    {
        var naturalEvent = NaturalEvent.Create(Storm(), Now);
        var changes = naturalEvent.Apply(Storm() with { Title = "Hurricane Renamed" }, Now.AddHours(1));

        Assert.Equal(EventChanges.DetailsChanged, changes);
        Assert.False(changes.AffectsImpacts);
        Assert.Equal("Hurricane Renamed", naturalEvent.Title);
    }

    [Theory]
    [InlineData("Hurricane Test  ", "  descrição com espaços ")]
    [InlineData("Hurricane Test", "")]
    public void Texto_com_espacos_nao_conta_como_mudanca(string title, string description)
    {
        var naturalEvent = NaturalEvent.Create(Storm() with { Title = title, Description = description }, Now);
        Assert.Equal(EventChanges.None, naturalEvent.Apply(Storm() with { Title = title, Description = description }, Now.AddHours(1)));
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

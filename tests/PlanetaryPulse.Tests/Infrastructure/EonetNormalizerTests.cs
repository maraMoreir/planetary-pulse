using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;
using PlanetaryPulse.Infrastructure.Eonet;
using PlanetaryPulse.Tests.Fixtures;

namespace PlanetaryPulse.Tests.Infrastructure;

public class EonetNormalizerTests
{
    private static readonly IReadOnlyList<EonetEvent> Events = FixtureLoader.LoadOpenEvents();

    private static EventSnapshot Snapshot(string id) =>
        EonetNormalizer.Normalize(Events.Single(e => e.Id == id)) switch
        {
            EventSnapshot s => s,
            RejectedEvent r => throw new Xunit.Sdk.XunitException($"Rejeitado: {r.Reason}"),
        };

    [Fact]
    public void Tempestade_vira_serie_de_pontos_com_lat_lon_na_ordem_certa()
    {
        var storm = Snapshot("EONET_25063");

        Assert.Equal(EventCategory.SevereStorms, storm.Category);
        Assert.Equal("severeStorms", storm.SourceCategoryId);
        Assert.Equal(2, storm.Geometries.Count);
        var last = Assert.IsType<PointShape>(storm.Geometries[^1].Shape);
        Assert.Equal(23.3, last.Position.Latitude);
        Assert.Equal(-91.2, last.Position.Longitude);
        Assert.Equal(70, storm.Geometries[^1].MagnitudeValue);
        Assert.Equal("kts", storm.Geometries[^1].MagnitudeUnit);
        Assert.Equal(DateTimeKind.Utc, storm.Geometries[0].ObservedAt.Kind);
    }

    [Fact]
    public void Poligono_usa_o_anel_externo()
    {
        var flood = Snapshot("EONET_25050");
        var polygon = Assert.IsType<PolygonShape>(flood.Geometries.Single().Shape);
        Assert.Equal(5, polygon.Ring.Count);
        Assert.Equal(new GeoCoordinate(-30.3, -51.6), polygon.Ring[0]);
    }

    [Fact]
    public void Gelo_marinho_e_normalizado_para_gelo_e_neve() => Assert.Equal(EventCategory.IceAndSnow, Snapshot("EONET_25001").Category);

    [Fact]
    public void Evento_com_coordenadas_invalidas_e_rejeitado()
    {
        var result = EonetNormalizer.Normalize(Events.Single(e => e.Id == "EONET_99999"));
        var rejected = Assert.IsType<RejectedEvent>(result switch { RejectedEvent r => r, EventSnapshot => null });
        Assert.Equal("EONET_99999", rejected.Id);
    }

    [Fact]
    public void Evento_sem_id_e_rejeitado()
    {
        var noId = Events[0] with { Id = " " };
        Assert.True(EonetNormalizer.Normalize(noId) is RejectedEvent);
    }
}

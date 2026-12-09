using PlanetaryPulse.Domain;
using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Tests.Domain;

public class GeoTests
{
    private static readonly GeoCoordinate SaoPaulo = new(-23.5505, -46.6333);
    private static readonly GeoCoordinate RioDeJaneiro = new(-22.9068, -43.1729);

    [Fact]
    public void Haversine_distancia_sao_paulo_rio_aproximadamente_361_km()
    {
        var d = SaoPaulo.DistanceKmTo(RioDeJaneiro);
        Assert.InRange(d, 355, 365);
        Assert.Equal(d, RioDeJaneiro.DistanceKmTo(SaoPaulo), 6);
    }

    [Fact]
    public void Haversine_distancia_zero_para_o_mesmo_ponto() => Assert.Equal(0, SaoPaulo.DistanceKmTo(SaoPaulo), 9);

    [Theory]
    [InlineData(91, 0)]
    [InlineData(-91, 0)]
    [InlineData(0, 181)]
    [InlineData(0, -180.5)]
    [InlineData(double.NaN, 0)]
    public void Coordenada_fora_do_intervalo_e_rejeitada(double lat, double lon)
    {
        Assert.Throws<DomainException>(() => new GeoCoordinate(lat, lon));
        Assert.False(GeoCoordinate.TryCreate(lat, lon, out _));
    }

    [Fact]
    public void FromLonLat_respeita_a_ordem_geojson()
    {
        var c = GeoCoordinate.FromLonLat(-115.21, 41.02);
        Assert.Equal(41.02, c.Latitude);
        Assert.Equal(-115.21, c.Longitude);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(5001)]
    public void Raio_invalido_e_rejeitado(double radius) =>
        Assert.Throws<DomainException>(() => new GeoRadius(SaoPaulo, radius));

    [Fact]
    public void BoundingBox_do_raio_contem_todos_os_pontos_do_circulo()
    {
        var radius = new GeoRadius(SaoPaulo, 400);
        var box = radius.ToBoundingBox();
        Assert.True(radius.Contains(RioDeJaneiro));
        Assert.True(box.Contains(RioDeJaneiro));
        Assert.False(box.CrossesAntimeridian);
    }

    [Fact]
    public void BoundingBox_cruza_o_antimeridiano_perto_de_180()
    {
        var fiji = new GeoCoordinate(-17.7, 179.5);
        var box = new GeoRadius(fiji, 300).ToBoundingBox();

        Assert.True(box.CrossesAntimeridian);
        Assert.True(box.Contains(new GeoCoordinate(-17.7, -179.5)));
        Assert.True(box.Contains(new GeoCoordinate(-17.7, 179.9)));
        Assert.False(box.Contains(new GeoCoordinate(-17.7, 170)));
    }

    [Fact]
    public void BoundingBox_que_alcanca_o_polo_cobre_todas_as_longitudes()
    {
        var box = new GeoRadius(new GeoCoordinate(88, 0), 500).ToBoundingBox();
        Assert.Equal(-180, box.MinLongitude);
        Assert.Equal(180, box.MaxLongitude);
        Assert.Equal(90, box.MaxLatitude);
    }

    [Fact]
    public void Poligono_contem_ponto_interno_com_distancia_zero_e_mede_ponto_externo()
    {
        var square = GeoShape.Polygon(
        [
            new(-30.3, -51.6), new(-30.3, -50.9), new(-29.7, -50.9), new(-29.7, -51.6), new(-30.3, -51.6),
        ]);

        Assert.Equal(0, square.DistanceKmFrom(new GeoCoordinate(-30.0, -51.2)));

        // ~1 grau de longitude a leste da borda (~96 km nessa latitude)
        var outside = square.DistanceKmFrom(new GeoCoordinate(-30.0, -49.9));
        Assert.InRange(outside, 90, 100);
        Assert.Equal(-30.0, square.Representative.Latitude, 6);
        Assert.Equal(-51.25, square.Representative.Longitude, 6);
    }

    [Fact]
    public void Linha_mede_distancia_ate_o_segmento_e_nao_apenas_aos_vertices()
    {
        var line = GeoShape.Line([new(0, 0), new(0, 10)]);
        // Ponto 1 grau ao norte do meio da linha: ~111 km, enquanto os vértices estão a ~556 km.
        Assert.InRange(line.DistanceKmFrom(new GeoCoordinate(1, 5)), 105, 125);
    }

    [Fact]
    public void Geometrias_invalidas_sao_rejeitadas()
    {
        Assert.Throws<DomainException>(() => GeoShape.Line([new(0, 0)]));
        Assert.Throws<DomainException>(() => GeoShape.Polygon([new(0, 0), new(1, 1)]));
    }
}

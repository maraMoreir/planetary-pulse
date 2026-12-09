namespace PlanetaryPulse.Domain.Geo;

/// <summary>
/// Geometria normalizada de um evento. Hierarquia <c>closed</c> (C# 15): o compilador conhece
/// todos os casos (ponto, linha, polígono), então os <c>switch</c> sobre ela são exaustivos sem <c>default</c>.
/// Coordenadas já validadas e em (lat, lon).
/// </summary>
public closed record GeoShape
{
    public abstract IReadOnlyList<GeoCoordinate> Points { get; }

    public GeometryKind Kind => this switch
    {
        PointShape => GeometryKind.Point,
        LineShape => GeometryKind.LineString,
        PolygonShape => GeometryKind.Polygon,
    };

    public static GeoShape Point(GeoCoordinate point) => new PointShape(point);

    public static GeoShape Line(IReadOnlyList<GeoCoordinate> points) =>
        points.Count >= 2 ? new LineShape([.. points]) : throw new DomainException("Uma linha precisa de ao menos 2 pontos.");

    public static GeoShape Polygon(IReadOnlyList<GeoCoordinate> ring) =>
        ring.Count >= 3 ? new PolygonShape([.. ring]) : throw new DomainException("Um polígono precisa de ao menos 3 pontos.");

    /// <summary>Ponto representativo: o próprio ponto ou o centróide dos vértices.</summary>
    public GeoCoordinate Representative => this switch
    {
        PointShape p => p.Position,
        LineShape l => Centroid(l.Points),
        PolygonShape g => Centroid(g.OpenRing),
    };

    public GeoBoundingBox BoundingBox => GeoBoundingBox.Enclosing(Points);

    /// <summary>
    /// Distância aproximada (km) de um ponto até a geometria: 0 se o ponto está dentro do polígono;
    /// caso contrário, a menor distância até os vértices/segmentos. Suficiente para o MVP;
    /// com PostGIS isso viraria ST_Distance(geography).
    /// </summary>
    public double DistanceKmFrom(GeoCoordinate point) => this switch
    {
        PointShape p => p.Position.DistanceKmTo(point),
        LineShape l => DistanceToPath(point, l.Points, closeRing: false),
        PolygonShape g => g.ContainsPlanar(point) ? 0 : DistanceToPath(point, g.OpenRing, closeRing: true),
    };

    public bool SameGeometryAs(GeoShape other) => Kind == other.Kind && Points.SequenceEqual(other.Points);

    private static GeoCoordinate Centroid(IReadOnlyList<GeoCoordinate> points) =>
        new(points.Average(p => p.Latitude), points.Average(p => p.Longitude));

    private static double DistanceToPath(GeoCoordinate p, IReadOnlyList<GeoCoordinate> path, bool closeRing)
    {
        var best = double.MaxValue;
        var segments = closeRing ? path.Count : path.Count - 1;
        for (var i = 0; i < path.Count; i++)
        {
            best = Math.Min(best, path[i].DistanceKmTo(p));
            if (i < segments) best = Math.Min(best, DistanceToSegmentKm(p, path[i], path[(i + 1) % path.Count]));
        }

        return best;
    }

    private static double DistanceToSegmentKm(GeoCoordinate p, GeoCoordinate a, GeoCoordinate b)
    {
        // Amostragem do segmento: simples e robusta (precisão ~ comprimento/16).
        const int samples = 16;
        var best = double.MaxValue;
        for (var s = 1; s < samples; s++)
        {
            var t = s / (double)samples;
            var sample = new GeoCoordinate(a.Latitude + (b.Latitude - a.Latitude) * t, a.Longitude + (b.Longitude - a.Longitude) * t);
            best = Math.Min(best, sample.DistanceKmTo(p));
        }

        return best;
    }
}

public sealed record PointShape(GeoCoordinate Position) : GeoShape
{
    public override IReadOnlyList<GeoCoordinate> Points => [Position];
}

public sealed record LineShape(IReadOnlyList<GeoCoordinate> Path) : GeoShape
{
    public override IReadOnlyList<GeoCoordinate> Points => Path;
}

public sealed record PolygonShape(IReadOnlyList<GeoCoordinate> Ring) : GeoShape
{
    public override IReadOnlyList<GeoCoordinate> Points => Ring;

    /// <summary>Anel sem o vértice de fechamento repetido (GeoJSON repete o primeiro ponto no fim).</summary>
    public IReadOnlyList<GeoCoordinate> OpenRing => Ring.Count > 3 && Ring[0] == Ring[^1] ? Ring.Take(Ring.Count - 1).ToArray() : Ring;

    /// <summary>Ray casting no plano lat/lon (adequado para os polígonos de eventos, que são pequenos).</summary>
    internal bool ContainsPlanar(GeoCoordinate p)
    {
        var ring = OpenRing;
        var inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var (pi, pj) = (ring[i], ring[j]);
            if ((pi.Latitude > p.Latitude) != (pj.Latitude > p.Latitude) &&
                p.Longitude < (pj.Longitude - pi.Longitude) * (p.Latitude - pi.Latitude) / (pj.Latitude - pi.Latitude) + pi.Longitude)
            {
                inside = !inside;
            }
        }

        return inside;
    }
}

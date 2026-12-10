namespace PlanetaryPulse.Domain.Geo;

/// <summary>
/// Geometria normalizada de um evento, com coordenadas já validadas.
/// Por ser uma hierarquia <c>closed</c>, os <c>switch</c> sobre ela são exaustivos sem <c>default</c>.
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

    public GeoCoordinate Representative => this switch
    {
        PointShape point => point.Position,
        LineShape line => Centroid(line.Points),
        PolygonShape polygon => Centroid(polygon.OpenRing),
    };

    public GeoBoundingBox BoundingBox => GeoBoundingBox.Enclosing(Points);

    /// <summary>
    /// Distância aproximada em km de um ponto até a geometria: zero dentro do polígono,
    /// senão a menor distância até os vértices e segmentos.
    /// </summary>
    public double DistanceKmFrom(GeoCoordinate target) => this switch
    {
        PointShape point => point.Position.DistanceKmTo(target),
        LineShape line => DistanceToPath(target, line.Points, closeRing: false),
        PolygonShape polygon => polygon.ContainsPlanar(target) ? 0 : DistanceToPath(target, polygon.OpenRing, closeRing: true),
    };

    public bool SameGeometryAs(GeoShape other) => Kind == other.Kind && Points.SequenceEqual(other.Points);

    private static GeoCoordinate Centroid(IReadOnlyList<GeoCoordinate> points) =>
        new(points.Average(point => point.Latitude), points.Average(point => point.Longitude));

    private static double DistanceToPath(GeoCoordinate target, IReadOnlyList<GeoCoordinate> path, bool closeRing)
    {
        var shortest = double.MaxValue;
        var segmentCount = closeRing ? path.Count : path.Count - 1;
        for (var index = 0; index < path.Count; index++)
        {
            shortest = Math.Min(shortest, path[index].DistanceKmTo(target));
            if (index < segmentCount)
            {
                var segmentEnd = path[(index + 1) % path.Count];
                shortest = Math.Min(shortest, DistanceToSegmentKm(target, path[index], segmentEnd));
            }
        }

        return shortest;
    }

    private static double DistanceToSegmentKm(GeoCoordinate target, GeoCoordinate segmentStart, GeoCoordinate segmentEnd)
    {
        const int sampleCount = 16;
        var shortest = double.MaxValue;
        for (var sampleIndex = 1; sampleIndex < sampleCount; sampleIndex++)
        {
            var fraction = sampleIndex / (double)sampleCount;
            var sample = new GeoCoordinate(
                segmentStart.Latitude + (segmentEnd.Latitude - segmentStart.Latitude) * fraction,
                segmentStart.Longitude + (segmentEnd.Longitude - segmentStart.Longitude) * fraction);
            shortest = Math.Min(shortest, sample.DistanceKmTo(target));
        }

        return shortest;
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

    /// <summary>Anel sem o vértice de fechamento que o GeoJSON repete no fim.</summary>
    public IReadOnlyList<GeoCoordinate> OpenRing => Ring.Count > 3 && Ring[0] == Ring[^1] ? Ring.Take(Ring.Count - 1).ToArray() : Ring;

    /// <summary>Ray casting no plano lat/lon, adequado para os polígonos pequenos dos eventos.</summary>
    internal bool ContainsPlanar(GeoCoordinate target)
    {
        var ring = OpenRing;
        var inside = false;
        for (int currentIndex = 0, previousIndex = ring.Count - 1; currentIndex < ring.Count; previousIndex = currentIndex++)
        {
            var current = ring[currentIndex];
            var previous = ring[previousIndex];
            var crossesLatitude = (current.Latitude > target.Latitude) != (previous.Latitude > target.Latitude);
            if (!crossesLatitude)
                continue;

            var intersectionLongitude = (previous.Longitude - current.Longitude) * (target.Latitude - current.Latitude) /
                                        (previous.Latitude - current.Latitude) + current.Longitude;
            if (target.Longitude < intersectionLongitude)
                inside = !inside;
        }

        return inside;
    }
}

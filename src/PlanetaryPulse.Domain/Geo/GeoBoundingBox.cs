namespace PlanetaryPulse.Domain.Geo;

/// <summary>
/// Retângulo lat/lon. Quando <see cref="MinLongitude"/> &gt; <see cref="MaxLongitude"/>
/// a caixa cruza o antimeridiano (180°).
/// </summary>
public readonly record struct GeoBoundingBox
{
    public double MinLatitude { get; }
    public double MinLongitude { get; }
    public double MaxLatitude { get; }
    public double MaxLongitude { get; }

    public GeoBoundingBox(double minLatitude, double minLongitude, double maxLatitude, double maxLongitude)
    {
        if (minLatitude > maxLatitude)
            throw new DomainException("MinLatitude não pode ser maior que MaxLatitude.");
        _ = new GeoCoordinate(minLatitude, minLongitude);
        _ = new GeoCoordinate(maxLatitude, maxLongitude);

        MinLatitude = minLatitude;
        MinLongitude = minLongitude;
        MaxLatitude = maxLatitude;
        MaxLongitude = maxLongitude;
    }

    public bool CrossesAntimeridian => MinLongitude > MaxLongitude;

    public bool Contains(GeoCoordinate coordinate)
    {
        if (coordinate.Latitude < MinLatitude || coordinate.Latitude > MaxLatitude)
            return false;

        return CrossesAntimeridian
            ? coordinate.Longitude >= MinLongitude || coordinate.Longitude <= MaxLongitude
            : coordinate.Longitude >= MinLongitude && coordinate.Longitude <= MaxLongitude;
    }

    public static GeoBoundingBox Enclosing(IEnumerable<GeoCoordinate> points)
    {
        double minLatitude = 90, maxLatitude = -90, minLongitude = 180, maxLongitude = -180;
        var hasPoints = false;
        foreach (var point in points)
        {
            hasPoints = true;
            minLatitude = Math.Min(minLatitude, point.Latitude);
            maxLatitude = Math.Max(maxLatitude, point.Latitude);
            minLongitude = Math.Min(minLongitude, point.Longitude);
            maxLongitude = Math.Max(maxLongitude, point.Longitude);
        }

        if (!hasPoints)
            throw new DomainException("É preciso ao menos um ponto para montar a caixa.");

        return new GeoBoundingBox(minLatitude, minLongitude, maxLatitude, maxLongitude);
    }
}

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

    public bool Contains(GeoCoordinate c)
    {
        if (c.Latitude < MinLatitude || c.Latitude > MaxLatitude) return false;
        return CrossesAntimeridian
            ? c.Longitude >= MinLongitude || c.Longitude <= MaxLongitude
            : c.Longitude >= MinLongitude && c.Longitude <= MaxLongitude;
    }

    public static GeoBoundingBox Enclosing(IEnumerable<GeoCoordinate> points)
    {
        double minLat = 90, maxLat = -90, minLon = 180, maxLon = -180;
        var any = false;
        foreach (var p in points)
        {
            any = true;
            minLat = Math.Min(minLat, p.Latitude);
            maxLat = Math.Max(maxLat, p.Latitude);
            minLon = Math.Min(minLon, p.Longitude);
            maxLon = Math.Max(maxLon, p.Longitude);
        }

        if (!any) throw new DomainException("É preciso ao menos um ponto para montar a caixa.");
        return new GeoBoundingBox(minLat, minLon, maxLat, maxLon);
    }
}

namespace PlanetaryPulse.Domain.Geo;

/// <summary>Círculo geográfico: centro + raio em km.</summary>
public readonly record struct GeoRadius
{
    public const double MaxRadiusKm = 5000;

    public GeoCoordinate Center { get; }
    public double RadiusKm { get; }

    public GeoRadius(GeoCoordinate center, double radiusKm)
    {
        if (double.IsNaN(radiusKm) || radiusKm <= 0 || radiusKm > MaxRadiusKm)
            throw new DomainException($"Raio inválido: {radiusKm} km. Deve ser maior que 0 e no máximo {MaxRadiusKm} km.");

        Center = center;
        RadiusKm = radiusKm;
    }

    public bool Contains(GeoCoordinate point) => Center.DistanceKmTo(point) <= RadiusKm;

    /// <summary>
    /// Caixa que envolve o círculo. Usada como pré-filtro barato (indexável no banco)
    /// antes do cálculo exato por Haversine.
    /// </summary>
    public GeoBoundingBox ToBoundingBox()
    {
        var latDelta = RadiusKm / GeoCoordinate.EarthRadiusKm * 180d / Math.PI;
        var minLat = Center.Latitude - latDelta;
        var maxLat = Center.Latitude + latDelta;

        // Se o círculo alcança um polo, todas as longitudes ficam dentro.
        if (minLat <= -90 || maxLat >= 90)
            return new GeoBoundingBox(Math.Max(minLat, -90), -180, Math.Min(maxLat, 90), 180);

        var lonDelta = Math.Asin(Math.Sin(RadiusKm / GeoCoordinate.EarthRadiusKm) /
                                 Math.Cos(GeoCoordinate.ToRadians(Center.Latitude))) * 180d / Math.PI;
        var minLon = Center.Longitude - lonDelta;
        var maxLon = Center.Longitude + lonDelta;

        if (lonDelta >= 180 || double.IsNaN(lonDelta))
            return new GeoBoundingBox(minLat, -180, maxLat, 180);
        if (minLon < -180) minLon += 360; // cruza o antimeridiano
        if (maxLon > 180) maxLon -= 360;

        return new GeoBoundingBox(minLat, minLon, maxLat, maxLon);
    }
}

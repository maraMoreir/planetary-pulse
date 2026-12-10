namespace PlanetaryPulse.Domain.Geo;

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
    /// Caixa que envolve o círculo, usada como pré-filtro indexável no banco
    /// antes do cálculo exato por Haversine.
    /// </summary>
    public GeoBoundingBox ToBoundingBox()
    {
        var latitudeDelta = RadiusKm / GeoCoordinate.EarthRadiusKm * 180d / Math.PI;
        var minLatitude = Center.Latitude - latitudeDelta;
        var maxLatitude = Center.Latitude + latitudeDelta;

        var reachesPole = minLatitude <= -90 || maxLatitude >= 90;
        if (reachesPole)
            return new GeoBoundingBox(Math.Max(minLatitude, -90), -180, Math.Min(maxLatitude, 90), 180);

        var longitudeDelta = Math.Asin(Math.Sin(RadiusKm / GeoCoordinate.EarthRadiusKm) /
                                       Math.Cos(GeoCoordinate.ToRadians(Center.Latitude))) * 180d / Math.PI;
        if (longitudeDelta >= 180 || double.IsNaN(longitudeDelta))
            return new GeoBoundingBox(minLatitude, -180, maxLatitude, 180);

        var minLongitude = Center.Longitude - longitudeDelta;
        var maxLongitude = Center.Longitude + longitudeDelta;
        if (minLongitude < -180)
            minLongitude += 360;
        if (maxLongitude > 180)
            maxLongitude -= 360;

        return new GeoBoundingBox(minLatitude, minLongitude, maxLatitude, maxLongitude);
    }
}

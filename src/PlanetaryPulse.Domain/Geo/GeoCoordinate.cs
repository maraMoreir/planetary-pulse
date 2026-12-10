namespace PlanetaryPulse.Domain.Geo;

public readonly record struct GeoCoordinate
{
    public const double EarthRadiusKm = 6371.0088;

    public double Latitude { get; }
    public double Longitude { get; }

    public GeoCoordinate(double latitude, double longitude)
    {
        if (double.IsNaN(latitude) || latitude is < -90 or > 90)
            throw new DomainException($"Latitude inválida: {latitude}. Deve estar entre -90 e 90.");
        if (double.IsNaN(longitude) || longitude is < -180 or > 180)
            throw new DomainException($"Longitude inválida: {longitude}. Deve estar entre -180 e 180.");

        Latitude = latitude;
        Longitude = longitude;
    }

    /// <summary>Cria a partir do par GeoJSON/EONET, que vem na ordem [lon, lat].</summary>
    public static GeoCoordinate FromLonLat(double longitude, double latitude) => new(latitude, longitude);

    public static bool TryCreate(double latitude, double longitude, out GeoCoordinate coordinate)
    {
        if (!double.IsNaN(latitude) && !double.IsNaN(longitude) &&
            latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180)
        {
            coordinate = new GeoCoordinate(latitude, longitude);
            return true;
        }

        coordinate = default;
        return false;
    }

    /// <summary>Distância de grande círculo em km (fórmula de Haversine).</summary>
    public double DistanceKmTo(GeoCoordinate other)
    {
        var deltaLatitude = ToRadians(other.Latitude - Latitude);
        var deltaLongitude = ToRadians(other.Longitude - Longitude);
        var originLatitude = ToRadians(Latitude);
        var targetLatitude = ToRadians(other.Latitude);

        var haversine = Math.Sin(deltaLatitude / 2) * Math.Sin(deltaLatitude / 2) +
                        Math.Cos(originLatitude) * Math.Cos(targetLatitude) *
                        Math.Sin(deltaLongitude / 2) * Math.Sin(deltaLongitude / 2);
        var centralAngle = 2 * Math.Atan2(Math.Sqrt(haversine), Math.Sqrt(1 - haversine));
        return EarthRadiusKm * centralAngle;
    }

    internal static double ToRadians(double degrees) => degrees * Math.PI / 180d;

    public override string ToString() => $"({Latitude:F5}, {Longitude:F5})";
}

using System.Text.Json;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Infrastructure.Eonet;

public sealed record RejectedEvent(string? Id, string Reason);

public union NormalizationResult(EventSnapshot, RejectedEvent);

/// <summary>
/// Converte o payload da EONET num <see cref="EventSnapshot"/>: normaliza a categoria,
/// valida as coordenadas e descarta as geometrias inválidas.
/// </summary>
public static class EonetNormalizer
{
    public static NormalizationResult Normalize(EonetEvent source)
    {
        if (string.IsNullOrWhiteSpace(source.Id))
            return new RejectedEvent(null, "Evento sem id.");
        if (string.IsNullOrWhiteSpace(source.Title))
            return new RejectedEvent(source.Id, "Evento sem título.");

        var geometries = ParseGeometries(source.Geometry ?? []);
        if (geometries.Count == 0)
            return new RejectedEvent(source.Id, "Nenhuma geometria válida.");

        var primaryCategory = source.Categories?.FirstOrDefault(category => !string.IsNullOrWhiteSpace(category.Id));
        var sources = (source.Sources ?? [])
            .Where(eventSource => !string.IsNullOrWhiteSpace(eventSource.Id) && !string.IsNullOrWhiteSpace(eventSource.Url))
            .Select(eventSource => new EventSource(eventSource.Id!, eventSource.Url!))
            .ToArray();

        return new EventSnapshot(
            Id: source.Id.Trim(),
            Title: source.Title.Trim(),
            Description: source.Description,
            Link: source.Link,
            Category: EventCategory.FromEonetId(primaryCategory?.Id),
            SourceCategoryId: primaryCategory?.Id ?? "unknown",
            ClosedAt: source.Closed?.UtcDateTime,
            Sources: sources,
            Geometries: [.. geometries.OrderBy(geometry => geometry.ObservedAt)]);
    }

    private static List<GeometrySnapshot> ParseGeometries(IReadOnlyList<EonetGeometry> sourceGeometries)
    {
        var geometries = new List<GeometrySnapshot>(sourceGeometries.Count);
        foreach (var sourceGeometry in sourceGeometries)
        {
            if (sourceGeometry.Date is null)
                continue;
            if (TryParseShape(sourceGeometry.Type, sourceGeometry.Coordinates) is not { } shape)
                continue;

            var magnitudeUnit = string.IsNullOrWhiteSpace(sourceGeometry.MagnitudeUnit) ? null : sourceGeometry.MagnitudeUnit.Trim();
            geometries.Add(new GeometrySnapshot(sourceGeometry.Date.Value.UtcDateTime, shape, sourceGeometry.MagnitudeValue, magnitudeUnit));
        }

        return geometries;
    }

    internal static GeoShape? TryParseShape(string? type, JsonElement coordinates)
    {
        try
        {
            switch (type)
            {
                case "Point":
                    return TryReadPosition(coordinates, out var position) ? GeoShape.Point(position) : null;
                case "LineString":
                    return TryReadPositions(coordinates, out var line) && line.Count >= 2 ? GeoShape.Line(line) : null;
                case "Polygon":
                    if (coordinates.ValueKind != JsonValueKind.Array || coordinates.GetArrayLength() == 0)
                        return null;
                    var outerRing = coordinates[0];
                    return TryReadPositions(outerRing, out var ring) && ring.Count >= 3 ? GeoShape.Polygon(ring) : null;
                default:
                    return null;
            }
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static bool TryReadPositions(JsonElement array, out List<GeoCoordinate> positions)
    {
        positions = [];
        if (array.ValueKind != JsonValueKind.Array)
            return false;

        foreach (var item in array.EnumerateArray())
        {
            if (!TryReadPosition(item, out var position))
                return false;
            positions.Add(position);
        }

        return true;
    }

    private static bool TryReadPosition(JsonElement pair, out GeoCoordinate coordinate)
    {
        coordinate = default;
        return pair.ValueKind == JsonValueKind.Array && pair.GetArrayLength() >= 2 &&
               pair[0].TryGetDouble(out var longitude) && pair[1].TryGetDouble(out var latitude) &&
               GeoCoordinate.TryCreate(latitude, WrapLongitude(longitude), out coordinate);
    }

    /// <summary>
    /// A EONET às vezes manda longitudes fora de [-180, 180] perto do antimeridiano (ex.: 189 no Alasca).
    /// Traz de volta ao intervalo padrão; valores absurdos continuam inválidos.
    /// </summary>
    internal static double WrapLongitude(double longitude) => longitude switch
    {
        > 180 and <= 540 => longitude - 360,
        < -180 and >= -540 => longitude + 360,
        _ => longitude,
    };
}

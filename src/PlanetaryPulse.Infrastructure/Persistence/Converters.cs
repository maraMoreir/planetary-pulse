using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Infrastructure.Persistence;

/// <summary>Garante DateTime em UTC na ida e na volta, já que o SQLite devolve Kind=Unspecified.</summary>
internal sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    dateTime => dateTime.Kind == DateTimeKind.Utc ? dateTime : dateTime.ToUniversalTime(),
    storedDateTime => DateTime.SpecifyKind(storedDateTime, DateTimeKind.Utc));

internal sealed class EventCategoryConverter() : ValueConverter<EventCategory, string>(
    category => category.Code,
    code => EventCategory.FromCode(code));

/// <summary>Geometria gravada como JSON compacto: {"T":"Polygon","C":[[lon,lat],...]}.</summary>
internal sealed class GeoShapeConverter() : ValueConverter<GeoShape, string>(
    shape => Serialize(shape),
    json => Deserialize(json))
{
    private sealed record StoredShape(
        [property: JsonPropertyName("T")] GeometryKind Kind,
        [property: JsonPropertyName("C")] double[][] Coordinates);

    private static string Serialize(GeoShape shape)
    {
        double[][] coordinates = [.. shape.Points.Select(point => new[] { point.Longitude, point.Latitude })];
        return JsonSerializer.Serialize(new StoredShape(shape.Kind, coordinates));
    }

    private static GeoShape Deserialize(string json)
    {
        var stored = JsonSerializer.Deserialize<StoredShape>(json)
            ?? throw new InvalidOperationException("Geometria inválida no banco.");
        var points = stored.Coordinates
            .Select(lonLat => GeoCoordinate.FromLonLat(lonLat[0], lonLat[1]))
            .ToArray();

        return stored.Kind switch
        {
            GeometryKind.Point => GeoShape.Point(points[0]),
            GeometryKind.LineString => GeoShape.Line(points),
            GeometryKind.Polygon => GeoShape.Polygon(points),
            _ => throw new InvalidOperationException($"Tipo de geometria desconhecido: {stored.Kind}"),
        };
    }

    public static readonly ValueComparer<GeoShape> Comparer = new(
        (left, right) => left == null ? right == null : right != null && left.SameGeometryAs(right),
        shape => shape.Points.Aggregate((int)shape.Kind, (hash, point) => HashCode.Combine(hash, point)),
        shape => shape);
}

internal sealed class SourcesConverter() : ValueConverter<IReadOnlyList<EventSource>, string>(
    sources => JsonSerializer.Serialize(sources, (JsonSerializerOptions?)null),
    json => JsonSerializer.Deserialize<EventSource[]>(json, (JsonSerializerOptions?)null) ?? Array.Empty<EventSource>())
{
    public static readonly ValueComparer<IReadOnlyList<EventSource>> Comparer = new(
        (left, right) => left == null ? right == null : right != null && left.SequenceEqual(right),
        sources => sources.Aggregate(0, (hash, source) => HashCode.Combine(hash, source)),
        sources => sources.ToArray());
}

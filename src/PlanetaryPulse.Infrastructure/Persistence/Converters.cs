using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Infrastructure.Persistence;

/// <summary>Garante DateTime em UTC na ida e na volta (SQLite devolve Kind=Unspecified).</summary>
internal sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

internal sealed class EventCategoryConverter() : ValueConverter<EventCategory, string>(
    v => v.Code,
    v => EventCategory.FromCode(v));

/// <summary>Geometria serializada como JSON compacto {"t":"Polygon","c":[[lon,lat],...]}.</summary>
internal sealed class GeoShapeConverter() : ValueConverter<GeoShape, string>(
    v => Serialize(v),
    v => Deserialize(v))
{
    private sealed record Stored(GeometryKind T, double[][] C);

    private static string Serialize(GeoShape shape) =>
        JsonSerializer.Serialize(new Stored(shape.Kind, [.. shape.Points.Select(p => new[] { p.Longitude, p.Latitude })]));

    private static GeoShape Deserialize(string json)
    {
        var stored = JsonSerializer.Deserialize<Stored>(json) ?? throw new InvalidOperationException("Geometria inválida no banco.");
        var points = stored.C.Select(c => GeoCoordinate.FromLonLat(c[0], c[1])).ToArray();
        return stored.T switch
        {
            GeometryKind.Point => GeoShape.Point(points[0]),
            GeometryKind.LineString => GeoShape.Line(points),
            GeometryKind.Polygon => GeoShape.Polygon(points),
            _ => throw new InvalidOperationException($"Tipo de geometria desconhecido: {stored.T}"),
        };
    }

    public static readonly ValueComparer<GeoShape> Comparer = new(
        (a, b) => a == null ? b == null : b != null && a.SameGeometryAs(b),
        v => v.Points.Aggregate((int)v.Kind, (h, p) => HashCode.Combine(h, p)),
        v => v);
}

internal sealed class SourcesConverter() : ValueConverter<IReadOnlyList<EventSource>, string>(
    v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
    v => JsonSerializer.Deserialize<EventSource[]>(v, (JsonSerializerOptions?)null) ?? Array.Empty<EventSource>())
{
    public static readonly ValueComparer<IReadOnlyList<EventSource>> Comparer = new(
        (a, b) => a == null ? b == null : b != null && a.SequenceEqual(b),
        v => v.Aggregate(0, (h, s) => HashCode.Combine(h, s)),
        v => v.ToArray());
}

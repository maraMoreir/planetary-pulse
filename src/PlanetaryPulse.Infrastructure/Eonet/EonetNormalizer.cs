using System.Text.Json;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Infrastructure.Eonet;

public sealed record RejectedEvent(string? Id, string Reason);

/// <summary>Resultado da normalização: um snapshot válido ou o motivo da rejeição (union do C# 15).</summary>
public union NormalizationResult(EventSnapshot, RejectedEvent);

/// <summary>
/// Converte o payload da EONET num <see cref="EventSnapshot"/> de domínio:
/// categoria normalizada, coordenadas [lon, lat] → (lat, lon) validadas, geometrias inválidas descartadas.
/// </summary>
public static class EonetNormalizer
{
    public static NormalizationResult Normalize(EonetEvent source)
    {
        if (string.IsNullOrWhiteSpace(source.Id)) return new RejectedEvent(null, "Evento sem id.");
        if (string.IsNullOrWhiteSpace(source.Title)) return new RejectedEvent(source.Id, "Evento sem título.");

        var geometries = new List<GeometrySnapshot>(source.Geometry?.Count ?? 0);
        foreach (var g in source.Geometry ?? [])
        {
            if (g.Date is null) continue;
            if (TryParseShape(g.Type, g.Coordinates) is not { } shape) continue;
            geometries.Add(new GeometrySnapshot(g.Date.Value.UtcDateTime, shape, g.MagnitudeValue,
                string.IsNullOrWhiteSpace(g.MagnitudeUnit) ? null : g.MagnitudeUnit.Trim()));
        }

        if (geometries.Count == 0) return new RejectedEvent(source.Id, "Nenhuma geometria válida.");

        var primaryCategory = source.Categories?.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Id));
        var sources = (source.Sources ?? [])
            .Where(s => !string.IsNullOrWhiteSpace(s.Id) && !string.IsNullOrWhiteSpace(s.Url))
            .Select(s => new EventSource(s.Id!, s.Url!))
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
            Geometries: [.. geometries.OrderBy(x => x.ObservedAt)]);
    }

    internal static GeoShape? TryParseShape(string? type, JsonElement coordinates)
    {
        try
        {
            switch (type)
            {
                case "Point":
                    return TryReadPosition(coordinates, out var p) ? GeoShape.Point(p) : null;
                case "LineString":
                    return TryReadPositions(coordinates, out var line) && line.Count >= 2 ? GeoShape.Line(line) : null;
                case "Polygon":
                    // GeoJSON: lista de anéis; o primeiro é o externo.
                    if (coordinates.ValueKind != JsonValueKind.Array || coordinates.GetArrayLength() == 0) return null;
                    return TryReadPositions(coordinates[0], out var ring) && ring.Count >= 3 ? GeoShape.Polygon(ring) : null;
                default:
                    return null;
            }
        }
        catch (InvalidOperationException)
        {
            return null; // JSON com formato inesperado
        }
    }

    private static bool TryReadPositions(JsonElement array, out List<GeoCoordinate> positions)
    {
        positions = [];
        if (array.ValueKind != JsonValueKind.Array) return false;
        foreach (var item in array.EnumerateArray())
        {
            if (!TryReadPosition(item, out var p)) return false;
            positions.Add(p);
        }

        return true;
    }

    private static bool TryReadPosition(JsonElement pair, out GeoCoordinate coordinate)
    {
        coordinate = default;
        return pair.ValueKind == JsonValueKind.Array && pair.GetArrayLength() >= 2 &&
               pair[0].TryGetDouble(out var lon) && pair[1].TryGetDouble(out var lat) &&
               GeoCoordinate.TryCreate(lat, WrapLongitude(lon), out coordinate);
    }

    /// <summary>
    /// A EONET às vezes manda longitudes fora de [-180, 180] para eventos perto do antimeridiano
    /// (ex.: 189 no Alasca). Normaliza para o intervalo padrão; valores absurdos continuam inválidos.
    /// </summary>
    internal static double WrapLongitude(double lon) => lon switch
    {
        > 180 and <= 540 => lon - 360,
        < -180 and >= -540 => lon + 360,
        _ => lon,
    };
}

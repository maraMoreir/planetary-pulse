using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlanetaryPulse.Infrastructure.Eonet;

// Contrato da EONET API v3 (https://eonet.gsfc.nasa.gov/docs/v3). Só os campos usados.

public sealed record EonetEventsResponse(
    [property: JsonPropertyName("events")] IReadOnlyList<EonetEvent>? Events);

public sealed record EonetEvent(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("link")] string? Link,
    [property: JsonPropertyName("closed")] DateTimeOffset? Closed,
    [property: JsonPropertyName("categories")] IReadOnlyList<EonetCategory>? Categories,
    [property: JsonPropertyName("sources")] IReadOnlyList<EonetSource>? Sources,
    [property: JsonPropertyName("geometry")] IReadOnlyList<EonetGeometry>? Geometry);

public sealed record EonetCategory(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("title")] string? Title);

public sealed record EonetSource(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("url")] string? Url);

public sealed record EonetGeometry(
    [property: JsonPropertyName("magnitudeValue")] double? MagnitudeValue,
    [property: JsonPropertyName("magnitudeUnit")] string? MagnitudeUnit,
    [property: JsonPropertyName("date")] DateTimeOffset? Date,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("coordinates")] JsonElement Coordinates);

using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Domain.Events;

/// <summary>Estado de um evento como reportado pela fonte, já normalizado.</summary>
public sealed record EventSnapshot(
    string Id,
    string Title,
    string? Description,
    string? Link,
    EventCategory Category,
    string SourceCategoryId,
    DateTime? ClosedAt,
    IReadOnlyList<EventSource> Sources,
    IReadOnlyList<GeometrySnapshot> Geometries);

public sealed record GeometrySnapshot(DateTime ObservedAt, GeoShape Shape, double? MagnitudeValue, string? MagnitudeUnit);

public sealed record EventSource(string Id, string Url);

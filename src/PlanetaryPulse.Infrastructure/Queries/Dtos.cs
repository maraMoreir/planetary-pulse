using PlanetaryPulse.Domain.Areas;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Impacts;

namespace PlanetaryPulse.Infrastructure.Queries;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public sealed record CoordinateDto(double Latitude, double Longitude);

public sealed record CategoryDto(string Code, string Name);

public sealed record MagnitudeDto(double Value, string? Unit);

public sealed record EventSummaryDto(
    string Id,
    string Title,
    CategoryDto Category,
    EventStatus Status,
    DateTime? ClosedAt,
    DateTime FirstObservedAt,
    DateTime LastObservedAt,
    CoordinateDto LatestPosition,
    MagnitudeDto? LatestMagnitude,
    double? DistanceKm);

/// <summary>Linha compacta para plotar milhares de eventos no mapa de uma vez.</summary>
public sealed record MapEventDto(
    string Id,
    string Title,
    string Category,
    EventStatus Status,
    double Latitude,
    double Longitude,
    double? Magnitude,
    string? MagnitudeUnit,
    DateTime FirstObservedAt,
    DateTime LastObservedAt);

public sealed record BoundingBoxDto(double MinLatitude, double MinLongitude, double MaxLatitude, double MaxLongitude);

/// <summary>Geometria no formato GeoJSON (coordenadas [lon, lat]) para facilitar o consumo por mapas.</summary>
public sealed record GeometryDto(DateTime ObservedAt, string Type, object Coordinates, MagnitudeDto? Magnitude);

public sealed record EventUpdateDto(DateTime RecordedAt, EventUpdateKind Kind, string Description);

public sealed record EventSourceDto(string Id, string Url);

public sealed record EventDetailsDto(
    string Id,
    string Title,
    string? Description,
    string? Link,
    CategoryDto Category,
    string SourceCategoryId,
    EventStatus Status,
    DateTime? ClosedAt,
    DateTime FirstObservedAt,
    DateTime LastObservedAt,
    CoordinateDto LatestPosition,
    MagnitudeDto? LatestMagnitude,
    BoundingBoxDto LatestExtent,
    IReadOnlyList<EventSourceDto> Sources,
    IReadOnlyList<GeometryDto> Geometries,
    IReadOnlyList<EventUpdateDto> History,
    int ActiveImpacts);

public sealed record MonitoredAreaDto(
    Guid Id,
    string Name,
    AreaKind Kind,
    CoordinateDto Center,
    double RadiusKm,
    DateTime CreatedAt,
    int ActiveImpacts);

public sealed record AreaImpactDto(
    EventSummaryDto Event,
    double DistanceKm,
    ImpactSeverity Severity,
    DateTime FirstMatchedAt,
    DateTime LastEvaluatedAt);

public sealed record AreaImpactsDto(MonitoredAreaDto Area, IReadOnlyList<AreaImpactDto> Impacts);

public sealed record CategoryStatsDto(string Code, string Name, int OpenEvents, int ClosedEvents);

public sealed record SyncStatusDto(
    long Id,
    string Status,
    DateTime StartedAt,
    DateTime? FinishedAt,
    int Fetched,
    int Created,
    int Updated,
    int Unchanged,
    int Rejected,
    int ImpactsMatched,
    int ImpactsResolved,
    string? Error);

internal static class Mapping
{
    public static CategoryDto ToDto(this EventCategory c) => new(c.Code, c.Name);

    public static MagnitudeDto? Magnitude(double? value, string? unit) => value is { } v ? new MagnitudeDto(v, unit) : null;
}

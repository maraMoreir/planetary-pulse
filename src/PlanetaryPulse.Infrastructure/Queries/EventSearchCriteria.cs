using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;

namespace PlanetaryPulse.Infrastructure.Queries;

/// <summary>Filtros já validados de <c>GET /api/v1/events</c>.</summary>
public sealed record EventSearchCriteria(
    EventCategory? Category,
    EventStatus? Status,
    DateTime? From,
    DateTime? To,
    GeoRadius? Near,
    int Page,
    int PageSize)
{
    public const int MaxPageSize = 100;

    public string CacheKey =>
        $"events:v1:{Category?.Code}:{Status}:{From:O}:{To:O}:{Near?.Center.Latitude:F4}:{Near?.Center.Longitude:F4}:{Near?.RadiusKm:F2}:{Page}:{PageSize}";
}

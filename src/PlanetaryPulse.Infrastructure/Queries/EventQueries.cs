using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;
using PlanetaryPulse.Infrastructure.Caching;
using PlanetaryPulse.Infrastructure.Persistence;
using PlanetaryPulse.Infrastructure.Sync;

namespace PlanetaryPulse.Infrastructure.Queries;

/// <summary>Lado de leitura dos eventos: consultas sem tracking, com cache por tag.</summary>
public sealed class EventQueries(PulseDbContext dbContext, HybridCache cache)
{
    public const int MaxMapPoints = 20_000;

    private const int MaxProximityCandidates = 5_000;

    internal static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(10),
        LocalCacheExpiration = TimeSpan.FromMinutes(5),
    };

    public ValueTask<PagedResult<EventSummaryDto>> SearchAsync(EventSearchCriteria criteria, CancellationToken ct) =>
        cache.GetOrCreateAsync(criteria.CacheKey, async cancellationToken => await SearchUncachedAsync(criteria, cancellationToken),
            EntryOptions, [CacheTags.Events], ct);

    public ValueTask<IReadOnlyList<MapEventDto>> GetMapAsync(EventSearchCriteria criteria, CancellationToken ct) =>
        cache.GetOrCreateAsync("map:" + criteria.CacheKey, async cancellationToken => await GetMapUncachedAsync(criteria, cancellationToken),
            EntryOptions, [CacheTags.Events], ct);

    public ValueTask<EventDetailsDto?> GetDetailsAsync(string id, CancellationToken ct) =>
        cache.GetOrCreateAsync($"event:v1:{id}", async cancellationToken => await GetDetailsUncachedAsync(id, cancellationToken),
            EntryOptions, [CacheTags.Events], ct);

    public ValueTask<IReadOnlyList<CategoryStatsDto>> GetCategoriesAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync("catalog:categories:v1", async cancellationToken => await GetCategoriesUncachedAsync(cancellationToken),
            EntryOptions, [CacheTags.Catalog], ct);

    public async Task<SyncStatusDto?> GetLatestSyncAsync(CancellationToken ct)
    {
        var run = await dbContext.SyncRuns.AsNoTracking().OrderByDescending(syncRun => syncRun.Id).FirstOrDefaultAsync(ct);
        if (run is null)
            return null;

        return new SyncStatusDto(run.Id, run.Status.ToString(), run.StartedAt, run.FinishedAt, run.Fetched, run.Created,
            run.Updated, run.Unchanged, run.Rejected, run.ImpactsMatched, run.ImpactsResolved, run.Error);
    }

    private async Task<PagedResult<EventSummaryDto>> SearchUncachedAsync(EventSearchCriteria criteria, CancellationToken ct)
    {
        var query = ApplyFilters(dbContext.Events.AsNoTracking(), criteria);
        var skip = (criteria.Page - 1) * criteria.PageSize;

        if (criteria.Near is not { } near)
        {
            var totalCount = await query.CountAsync(ct);
            var rows = await query
                .OrderByDescending(naturalEvent => naturalEvent.LastObservedAt)
                .ThenBy(naturalEvent => naturalEvent.Id)
                .Skip(skip)
                .Take(criteria.PageSize)
                .Select(SummaryRow.Projection)
                .ToListAsync(ct);

            return new PagedResult<EventSummaryDto>([.. rows.Select(row => row.ToDto(null))], criteria.Page, criteria.PageSize, totalCount);
        }

        var candidates = await ApplyNear(query, near)
            .Take(MaxProximityCandidates)
            .Select(SummaryRow.Projection)
            .ToListAsync(ct);

        var withinRadius = candidates
            .Select(row => (Row: row, DistanceKm: near.Center.DistanceKmTo(row.LatestPosition)))
            .Where(candidate => candidate.DistanceKm <= near.RadiusKm)
            .OrderBy(candidate => candidate.DistanceKm)
            .ThenBy(candidate => candidate.Row.Id)
            .ToList();

        var pageItems = withinRadius
            .Skip(skip)
            .Take(criteria.PageSize)
            .Select(candidate => candidate.Row.ToDto(Math.Round(candidate.DistanceKm, 3)));

        return new PagedResult<EventSummaryDto>([.. pageItems], criteria.Page, criteria.PageSize, withinRadius.Count);
    }

    private async Task<IReadOnlyList<MapEventDto>> GetMapUncachedAsync(EventSearchCriteria criteria, CancellationToken ct)
    {
        var query = ApplyFilters(dbContext.Events.AsNoTracking(), criteria);
        if (criteria.Near is { } near)
            query = ApplyNear(query, near);

        var rows = await query
            .OrderByDescending(naturalEvent => naturalEvent.LastObservedAt)
            .Take(MaxMapPoints)
            .Select(SummaryRow.Projection)
            .ToListAsync(ct);

        return
        [
            .. rows
                .Where(row => criteria.Near is not { } radius || radius.Contains(row.LatestPosition))
                .Select(row => new MapEventDto(row.Id, row.Title, row.Category.Code, row.Status, row.LatestLatitude, row.LatestLongitude,
                    row.LatestMagnitudeValue, row.LatestMagnitudeUnit, row.FirstObservedAt, row.LastObservedAt)),
        ];
    }

    private async Task<EventDetailsDto?> GetDetailsUncachedAsync(string id, CancellationToken ct)
    {
        var naturalEvent = await dbContext.Events.AsNoTracking()
            .Include(storedEvent => storedEvent.Geometries)
            .Include(storedEvent => storedEvent.History)
            .AsSplitQuery()
            .FirstOrDefaultAsync(storedEvent => storedEvent.Id == id, ct);
        if (naturalEvent is null)
            return null;

        var activeImpacts = await dbContext.AreaImpactMatches.CountAsync(match => match.EventId == id && match.IsActive, ct);

        return new EventDetailsDto(
            naturalEvent.Id,
            naturalEvent.Title,
            naturalEvent.Description,
            naturalEvent.Link,
            naturalEvent.Category.ToDto(),
            naturalEvent.SourceCategoryId,
            naturalEvent.Status,
            naturalEvent.ClosedAt,
            naturalEvent.FirstObservedAt,
            naturalEvent.LastObservedAt,
            new CoordinateDto(naturalEvent.LatestLatitude, naturalEvent.LatestLongitude),
            Mapping.Magnitude(naturalEvent.LatestMagnitudeValue, naturalEvent.LatestMagnitudeUnit),
            new BoundingBoxDto(naturalEvent.MinLatitude, naturalEvent.MinLongitude, naturalEvent.MaxLatitude, naturalEvent.MaxLongitude),
            [.. naturalEvent.Sources.Select(source => new EventSourceDto(source.Id, source.Url))],
            [.. naturalEvent.Geometries.OrderBy(geometry => geometry.ObservedAt).Select(ToGeometryDto)],
            [
                .. naturalEvent.History
                    .OrderBy(update => update.RecordedAt)
                    .ThenBy(update => update.Id)
                    .Select(update => new EventUpdateDto(update.RecordedAt, update.Kind, update.Description)),
            ],
            activeImpacts);
    }

    private async Task<IReadOnlyList<CategoryStatsDto>> GetCategoriesUncachedAsync(CancellationToken ct)
    {
        var counts = await dbContext.Events.AsNoTracking()
            .GroupBy(naturalEvent => new { naturalEvent.Category, naturalEvent.Status })
            .Select(group => new { group.Key.Category, group.Key.Status, Count = group.Count() })
            .ToListAsync(ct);

        int CountFor(EventCategory category, EventStatus status) =>
            counts.Where(entry => entry.Category == category && entry.Status == status).Sum(entry => entry.Count);

        return
        [
            .. EventCategory.All.Select(category => new CategoryStatsDto(
                category.Code,
                category.Name,
                CountFor(category, EventStatus.Open),
                CountFor(category, EventStatus.Closed))),
        ];
    }

    private static IQueryable<NaturalEvent> ApplyFilters(IQueryable<NaturalEvent> query, EventSearchCriteria criteria)
    {
        if (criteria.Category is not null)
            query = query.Where(naturalEvent => naturalEvent.Category == criteria.Category);
        if (criteria.Status is not null)
            query = query.Where(naturalEvent => naturalEvent.Status == criteria.Status);
        if (criteria.From is not null)
            query = query.Where(naturalEvent => naturalEvent.LastObservedAt >= criteria.From);
        if (criteria.To is not null)
            query = query.Where(naturalEvent => naturalEvent.FirstObservedAt <= criteria.To);

        return query;
    }

    /// <summary>
    /// Pré-filtro espacial: no PostgreSQL usa ST_DWithin sobre a coluna <c>location</c> (índice GiST);
    /// no SQLite, a caixa envolvente sobre as colunas indexadas de latitude e longitude.
    /// </summary>
    private IQueryable<NaturalEvent> ApplyNear(IQueryable<NaturalEvent> query, GeoRadius near)
    {
        if (!dbContext.Database.IsNpgsql())
            return query.WhereLatestPositionIn(near.ToBoundingBox());

        var latitude = near.Center.Latitude;
        var longitude = near.Center.Longitude;
        var radiusMeters = near.RadiusKm * 1000;
        var idsWithinRadius = dbContext.Database.SqlQuery<string>(
            $"""SELECT "Id" AS "Value" FROM natural_events WHERE ST_DWithin(location, ST_SetSRID(ST_MakePoint({longitude}, {latitude}), 4326)::geography, {radiusMeters})""");
        return query.Where(naturalEvent => idsWithinRadius.Contains(naturalEvent.Id));
    }

    private static GeometryDto ToGeometryDto(EventGeometry geometry)
    {
        static double[] ToLonLat(GeoCoordinate coordinate) => [coordinate.Longitude, coordinate.Latitude];

        var (type, coordinates) = geometry.Shape switch
        {
            PointShape point => ("Point", (object)ToLonLat(point.Position)),
            LineShape line => ("LineString", line.Path.Select(ToLonLat).ToArray()),
            PolygonShape polygon => ("Polygon", new[] { polygon.Ring.Select(ToLonLat).ToArray() }),
        };

        return new GeometryDto(geometry.ObservedAt, type, coordinates, Mapping.Magnitude(geometry.MagnitudeValue, geometry.MagnitudeUnit));
    }
}

/// <summary>Projeção enxuta usada nas listagens, sem carregar geometrias e histórico.</summary>
internal sealed record SummaryRow(
    string Id, string Title, EventCategory Category, EventStatus Status, DateTime? ClosedAt,
    DateTime FirstObservedAt, DateTime LastObservedAt, double LatestLatitude, double LatestLongitude,
    double? LatestMagnitudeValue, string? LatestMagnitudeUnit)
{
    public static readonly Expression<Func<NaturalEvent, SummaryRow>> Projection = naturalEvent =>
        new SummaryRow(naturalEvent.Id, naturalEvent.Title, naturalEvent.Category, naturalEvent.Status, naturalEvent.ClosedAt,
            naturalEvent.FirstObservedAt, naturalEvent.LastObservedAt, naturalEvent.LatestLatitude, naturalEvent.LatestLongitude,
            naturalEvent.LatestMagnitudeValue, naturalEvent.LatestMagnitudeUnit);

    public GeoCoordinate LatestPosition => new(LatestLatitude, LatestLongitude);

    public EventSummaryDto ToDto(double? distanceKm) => new(
        Id, Title, Category.ToDto(), Status, ClosedAt, FirstObservedAt, LastObservedAt,
        new CoordinateDto(LatestLatitude, LatestLongitude),
        Mapping.Magnitude(LatestMagnitudeValue, LatestMagnitudeUnit), distanceKm);
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;
using PlanetaryPulse.Infrastructure.Caching;
using PlanetaryPulse.Infrastructure.Persistence;
using PlanetaryPulse.Infrastructure.Sync;

namespace PlanetaryPulse.Infrastructure.Queries;

/// <summary>Lado de leitura dos eventos: consultas sem tracking, com cache por tag.</summary>
public sealed class EventQueries(PulseDbContext db, HybridCache cache)
{
    /// <summary>Limite de candidatos carregados quando há filtro de proximidade (pré-filtro por caixa).</summary>
    private const int MaxProximityCandidates = 5_000;

    internal static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(10),
        LocalCacheExpiration = TimeSpan.FromMinutes(5),
    };

    public ValueTask<PagedResult<EventSummaryDto>> SearchAsync(EventSearchCriteria criteria, CancellationToken ct) =>
        cache.GetOrCreateAsync(criteria.CacheKey, async token => await SearchUncachedAsync(criteria, token),
            EntryOptions, [CacheTags.Events], ct);

    /// <summary>
    /// Pré-filtro espacial. No PostgreSQL usa a coluna <c>location</c> (geography, índice GiST) com ST_DWithin;
    /// no SQLite, a caixa envolvente sobre as colunas indexadas de latitude/longitude.
    /// </summary>
    private IQueryable<NaturalEvent> ApplyNear(IQueryable<NaturalEvent> query, GeoRadius near)
    {
        if (!db.Database.IsNpgsql()) return query.WhereLatestPositionIn(near.ToBoundingBox());

        var (lat, lon, meters) = (near.Center.Latitude, near.Center.Longitude, near.RadiusKm * 1000);
        var ids = db.Database.SqlQuery<string>(
            $"""SELECT "Id" AS "Value" FROM natural_events WHERE ST_DWithin(location, ST_SetSRID(ST_MakePoint({lon}, {lat}), 4326)::geography, {meters})""");
        return query.Where(e => ids.Contains(e.Id));
    }

    private async Task<PagedResult<EventSummaryDto>> SearchUncachedAsync(EventSearchCriteria c, CancellationToken ct)
    {
        IQueryable<NaturalEvent> query = db.Events.AsNoTracking();
        if (c.Category is not null) query = query.Where(e => e.Category == c.Category);
        if (c.Status is not null) query = query.Where(e => e.Status == c.Status);
        // Janela de datas: eventos ativos (observados) em algum momento dentro dela.
        if (c.From is not null) query = query.Where(e => e.LastObservedAt >= c.From);
        if (c.To is not null) query = query.Where(e => e.FirstObservedAt <= c.To);

        if (c.Near is not { } near)
        {
            var total = await query.CountAsync(ct);
            var rows = await query
                .OrderByDescending(e => e.LastObservedAt).ThenBy(e => e.Id)
                .Skip((c.Page - 1) * c.PageSize).Take(c.PageSize)
                .Select(SummaryRow.Projection)
                .ToListAsync(ct);
            return new PagedResult<EventSummaryDto>([.. rows.Select(r => r.ToDto(null))], c.Page, c.PageSize, total);
        }

        // Proximidade: pré-filtro espacial no banco (PostGIS ST_DWithin + GiST, ou caixa indexada no SQLite)
        // e distância exata por Haversine em memória.
        var candidates = await ApplyNear(query, near)
            .Take(MaxProximityCandidates)
            .Select(SummaryRow.Projection)
            .ToListAsync(ct);

        var within = candidates
            .Select(r => (Row: r, Distance: near.Center.DistanceKmTo(new GeoCoordinate(r.LatestLatitude, r.LatestLongitude))))
            .Where(x => x.Distance <= near.RadiusKm)
            .OrderBy(x => x.Distance).ThenBy(x => x.Row.Id)
            .ToList();

        var page = within.Skip((c.Page - 1) * c.PageSize).Take(c.PageSize)
            .Select(x => x.Row.ToDto(Math.Round(x.Distance, 3)));
        return new PagedResult<EventSummaryDto>([.. page], c.Page, c.PageSize, within.Count);
    }

    /// <summary>Limite de pontos devolvidos para o mapa.</summary>
    public const int MaxMapPoints = 20_000;

    /// <summary>Todos os eventos que atendem aos filtros (sem paginação), em formato compacto para o mapa.</summary>
    public ValueTask<IReadOnlyList<MapEventDto>> GetMapAsync(EventSearchCriteria c, CancellationToken ct) =>
        cache.GetOrCreateAsync("map:" + c.CacheKey, async token =>
        {
            IQueryable<NaturalEvent> query = db.Events.AsNoTracking();
            if (c.Category is not null) query = query.Where(e => e.Category == c.Category);
            if (c.Status is not null) query = query.Where(e => e.Status == c.Status);
            if (c.From is not null) query = query.Where(e => e.LastObservedAt >= c.From);
            if (c.To is not null) query = query.Where(e => e.FirstObservedAt <= c.To);
            if (c.Near is { } near) query = ApplyNear(query, near);

            var rows = await query
                .OrderByDescending(e => e.LastObservedAt)
                .Take(MaxMapPoints)
                .Select(SummaryRow.Projection)
                .ToListAsync(token);

            IReadOnlyList<MapEventDto> result =
            [
                .. rows
                    .Where(r => c.Near is not { } n || n.Contains(new GeoCoordinate(r.LatestLatitude, r.LatestLongitude)))
                    .Select(r => new MapEventDto(r.Id, r.Title, r.Category.Code, r.Status, r.LatestLatitude, r.LatestLongitude,
                        r.LatestMagnitudeValue, r.LatestMagnitudeUnit, r.FirstObservedAt, r.LastObservedAt)),
            ];
            return result;
        }, EntryOptions, [CacheTags.Events], ct);

    public ValueTask<EventDetailsDto?> GetDetailsAsync(string id, CancellationToken ct) =>
        cache.GetOrCreateAsync($"event:v1:{id}", async token => await GetDetailsUncachedAsync(id, token),
            EntryOptions, [CacheTags.Events], ct);

    private async Task<EventDetailsDto?> GetDetailsUncachedAsync(string id, CancellationToken ct)
    {
        var e = await db.Events.AsNoTracking()
            .Include(x => x.Geometries)
            .Include(x => x.History)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return null;

        var activeImpacts = await db.AreaImpactMatches.CountAsync(m => m.EventId == id && m.IsActive, ct);

        return new EventDetailsDto(
            e.Id, e.Title, e.Description, e.Link, e.Category.ToDto(), e.SourceCategoryId, e.Status, e.ClosedAt,
            e.FirstObservedAt, e.LastObservedAt,
            new CoordinateDto(e.LatestLatitude, e.LatestLongitude),
            Mapping.Magnitude(e.LatestMagnitudeValue, e.LatestMagnitudeUnit),
            new BoundingBoxDto(e.MinLatitude, e.MinLongitude, e.MaxLatitude, e.MaxLongitude),
            [.. e.Sources.Select(s => new EventSourceDto(s.Id, s.Url))],
            [.. e.Geometries.OrderBy(g => g.ObservedAt).Select(ToGeometryDto)],
            [.. e.History.OrderBy(h => h.RecordedAt).ThenBy(h => h.Id).Select(h => new EventUpdateDto(h.RecordedAt, h.Kind, h.Description))],
            activeImpacts);
    }

    public ValueTask<IReadOnlyList<CategoryStatsDto>> GetCategoriesAsync(CancellationToken ct) =>
        cache.GetOrCreateAsync("catalog:categories:v1", async token =>
        {
            var counts = await db.Events.AsNoTracking()
                .GroupBy(e => new { e.Category, e.Status })
                .Select(g => new { g.Key.Category, g.Key.Status, Count = g.Count() })
                .ToListAsync(token);

            IReadOnlyList<CategoryStatsDto> result =
            [
                .. EventCategory.All.Select(c => new CategoryStatsDto(c.Code, c.Name,
                    counts.Where(x => x.Category == c && x.Status == EventStatus.Open).Sum(x => x.Count),
                    counts.Where(x => x.Category == c && x.Status == EventStatus.Closed).Sum(x => x.Count))),
            ];
            return result;
        }, EntryOptions, [CacheTags.Catalog], ct);

    public async Task<SyncStatusDto?> GetLatestSyncAsync(CancellationToken ct)
    {
        var run = await db.SyncRuns.AsNoTracking().OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct);
        return run is null ? null : new SyncStatusDto(run.Id, run.Status.ToString(), run.StartedAt, run.FinishedAt,
            run.Fetched, run.Created, run.Updated, run.Unchanged, run.Rejected, run.ImpactsMatched, run.ImpactsResolved, run.Error);
    }

    private static GeometryDto ToGeometryDto(EventGeometry g)
    {
        static double[] Pair(GeoCoordinate p) => [p.Longitude, p.Latitude];
        var (type, coordinates) = g.Shape switch
        {
            PointShape p => ("Point", (object)Pair(p.Position)),
            LineShape l => ("LineString", l.Path.Select(Pair).ToArray()),
            PolygonShape poly => ("Polygon", new[] { poly.Ring.Select(Pair).ToArray() }),
        };
        return new GeometryDto(g.ObservedAt, type, coordinates, Mapping.Magnitude(g.MagnitudeValue, g.MagnitudeUnit));
    }
}

/// <summary>Projeção enxuta usada nas listagens (evita carregar geometrias e histórico).</summary>
internal sealed record SummaryRow(
    string Id, string Title, EventCategory Category, EventStatus Status, DateTime? ClosedAt,
    DateTime FirstObservedAt, DateTime LastObservedAt, double LatestLatitude, double LatestLongitude,
    double? LatestMagnitudeValue, string? LatestMagnitudeUnit)
{
    public static readonly System.Linq.Expressions.Expression<Func<NaturalEvent, SummaryRow>> Projection = e =>
        new SummaryRow(e.Id, e.Title, e.Category, e.Status, e.ClosedAt, e.FirstObservedAt, e.LastObservedAt,
            e.LatestLatitude, e.LatestLongitude, e.LatestMagnitudeValue, e.LatestMagnitudeUnit);

    public EventSummaryDto ToDto(double? distanceKm) => new(
        Id, Title, Category.ToDto(), Status, ClosedAt, FirstObservedAt, LastObservedAt,
        new CoordinateDto(LatestLatitude, LatestLongitude),
        Mapping.Magnitude(LatestMagnitudeValue, LatestMagnitudeUnit), distanceKm);
}

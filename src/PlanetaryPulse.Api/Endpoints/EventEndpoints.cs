using Polly.CircuitBreaker;
using Polly.Timeout;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;
using PlanetaryPulse.Infrastructure.Climate;
using PlanetaryPulse.Infrastructure.Queries;

namespace PlanetaryPulse.Api.Endpoints;

public sealed record EventSearchQuery(
    string? Category,
    string? Status,
    DateTimeOffset? From,
    DateTimeOffset? To,
    double? Lat,
    double? Lon,
    double? RadiusKm,
    int? Page,
    int? PageSize);

public union SearchValidation(EventSearchCriteria, ValidationErrors);

public static class EventEndpoints
{
    public static RouteGroupBuilder MapEventEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/events").WithTags("Events");

        group.MapGet("/", async ([AsParameters] EventSearchQuery query, EventQueries queries, CancellationToken ct) =>
                Validate(query) switch
                {
                    EventSearchCriteria criteria => Results.Ok(await queries.SearchAsync(criteria, ct)),
                    ValidationErrors errors => Results.ValidationProblem(errors.ToDictionary()),
                })
            .WithName("SearchEvents")
            .WithSummary("Busca paginada de eventos")
            .WithDescription("Filtros: category (código normalizado), status (open|closed), from/to (ISO-8601), proximidade (lat, lon, radiusKm), page, pageSize.")
            .Produces<PagedResult<EventSummaryDto>>()
            .ProducesValidationProblem();

        group.MapGet("/map", async ([AsParameters] EventSearchQuery query, EventQueries queries, CancellationToken ct) =>
                Validate(query) switch
                {
                    EventSearchCriteria criteria => Results.Ok(await queries.GetMapAsync(criteria, ct)),
                    ValidationErrors errors => Results.ValidationProblem(errors.ToDictionary()),
                })
            .WithName("GetEventsMap")
            .WithSummary("Todos os eventos filtrados, em formato compacto para o mapa (sem paginação)")
            .WithDescription("Aceita os mesmos filtros de /events; page e pageSize são ignorados. Limite de 20.000 pontos.")
            .Produces<IReadOnlyList<MapEventDto>>()
            .ProducesValidationProblem();

        group.MapGet("/{id}", async (string id, EventQueries queries, CancellationToken ct) =>
                await queries.GetDetailsAsync(id, ct) is { } details ? Results.Ok(details) : Results.NotFound())
            .WithName("GetEvent")
            .WithSummary("Detalhes do evento com geometrias e histórico de atualizações")
            .Produces<EventDetailsDto>()
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/{id}/climate", async (string id, ClimateService climate, ILogger<ClimateService> logger, CancellationToken ct) =>
            {
                try
                {
                    return await climate.GetForEventAsync(id, ct) is { } context ? Results.Ok(context) : Results.NotFound();
                }
                catch (Exception exception) when (exception is HttpRequestException or TimeoutRejectedException or BrokenCircuitException)
                {
                    logger.LogWarning(exception, "NASA POWER indisponível para o evento {EventId}", id);
                    return Results.Problem(
                        title: "Contexto climático indisponível",
                        detail: "A NASA POWER não respondeu. Tente novamente em instantes.",
                        statusCode: StatusCodes.Status503ServiceUnavailable);
                }
            })
            .WithName("GetEventClimate")
            .WithSummary("Contexto climático do local do evento (NASA POWER): 7 dias de temperatura, chuva, umidade e vento")
            .Produces<ClimateContextDto>()
            .Produces(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return api;
    }

    internal static SearchValidation Validate(EventSearchQuery query)
    {
        var errors = new ValidationErrors();

        EventCategory? category = null;
        if (!string.IsNullOrWhiteSpace(query.Category))
        {
            if (EventCategory.TryFromCode(query.Category, out var parsedCategory))
            {
                category = parsedCategory;
            }
            else
            {
                var acceptedCodes = EventCategory.All.Select(knownCategory => knownCategory.Code);
                errors.Add("category", $"Categoria desconhecida. Valores aceitos: {string.Join(", ", acceptedCodes)}.");
            }
        }

        EventStatus? status = query.Status?.Trim().ToLowerInvariant() switch
        {
            null or "" or "all" => null,
            "open" => EventStatus.Open,
            "closed" => EventStatus.Closed,
            _ => Invalid<EventStatus>(errors, "status", "Use open, closed ou all."),
        };

        if (query.From is { } from && query.To is { } to && from > to)
            errors.Add("from", "'from' deve ser anterior ou igual a 'to'.");

        GeoRadius? near = null;
        var proximityParameterCount = new[] { query.Lat, query.Lon, query.RadiusKm }.Count(value => value is not null);
        if (proximityParameterCount is > 0 and < 3)
        {
            errors.Add("radiusKm", "Para filtrar por proximidade informe lat, lon e radiusKm juntos.");
        }
        else if (proximityParameterCount == 3)
        {
            if (!GeoCoordinate.TryCreate(query.Lat!.Value, query.Lon!.Value, out var center))
                errors.Add("lat", "Coordenada inválida: lat ∈ [-90, 90] e lon ∈ [-180, 180].");
            else if (query.RadiusKm is not (> 0 and <= GeoRadius.MaxRadiusKm))
                errors.Add("radiusKm", $"radiusKm deve ser > 0 e ≤ {GeoRadius.MaxRadiusKm}.");
            else
                near = new GeoRadius(center, query.RadiusKm.Value);
        }

        var page = query.Page ?? 1;
        var pageSize = query.PageSize ?? 20;
        if (page < 1)
            errors.Add("page", "page deve ser ≥ 1.");
        if (pageSize is < 1 or > EventSearchCriteria.MaxPageSize)
            errors.Add("pageSize", $"pageSize deve estar entre 1 e {EventSearchCriteria.MaxPageSize}.");

        if (errors.Any)
            return errors;

        return new EventSearchCriteria(category, status, query.From?.UtcDateTime, query.To?.UtcDateTime, near, page, pageSize);
    }

    private static TValue? Invalid<TValue>(ValidationErrors errors, string field, string message) where TValue : struct
    {
        errors.Add(field, message);
        return null;
    }
}

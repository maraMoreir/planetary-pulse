using PlanetaryPulse.Infrastructure.Climate;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;
using PlanetaryPulse.Infrastructure.Queries;

namespace PlanetaryPulse.Api.Endpoints;

/// <summary>Parâmetros de query de <c>GET /api/v1/events</c>.</summary>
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

/// <summary>Resultado da validação dos filtros: critérios prontos ou erros (union do C# 15).</summary>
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
                catch (Exception ex) when (ex is HttpRequestException or Polly.Timeout.TimeoutRejectedException or Polly.CircuitBreaker.BrokenCircuitException)
                {
                    logger.LogWarning(ex, "NASA POWER indisponível para o evento {EventId}", id);
                    return Results.Problem(title: "Contexto climático indisponível", detail: "A NASA POWER não respondeu. Tente novamente em instantes.",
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

    internal static SearchValidation Validate(EventSearchQuery q)
    {
        var errors = new ValidationErrors();

        EventCategory? category = null;
        if (!string.IsNullOrWhiteSpace(q.Category))
        {
            if (EventCategory.TryFromCode(q.Category, out var c)) category = c;
            else errors.Add("category", $"Categoria desconhecida. Valores aceitos: {string.Join(", ", EventCategory.All.Select(x => x.Code))}.");
        }

        EventStatus? status = q.Status?.Trim().ToLowerInvariant() switch
        {
            null or "" or "all" => null,
            "open" => EventStatus.Open,
            "closed" => EventStatus.Closed,
            _ => Invalid<EventStatus>(errors, "status", "Use open, closed ou all."),
        };

        if (q.From is { } from && q.To is { } to && from > to)
            errors.Add("from", "'from' deve ser anterior ou igual a 'to'.");

        GeoRadius? near = null;
        var proximityParams = new[] { q.Lat, q.Lon, q.RadiusKm }.Count(v => v is not null);
        if (proximityParams is > 0 and < 3)
        {
            errors.Add("radiusKm", "Para filtrar por proximidade informe lat, lon e radiusKm juntos.");
        }
        else if (proximityParams == 3)
        {
            if (!GeoCoordinate.TryCreate(q.Lat!.Value, q.Lon!.Value, out var center))
                errors.Add("lat", "Coordenada inválida: lat ∈ [-90, 90] e lon ∈ [-180, 180].");
            else if (q.RadiusKm is not (> 0 and <= GeoRadius.MaxRadiusKm))
                errors.Add("radiusKm", $"radiusKm deve ser > 0 e ≤ {GeoRadius.MaxRadiusKm}.");
            else
                near = new GeoRadius(center, q.RadiusKm.Value);
        }

        var page = q.Page ?? 1;
        var pageSize = q.PageSize ?? 20;
        if (page < 1) errors.Add("page", "page deve ser ≥ 1.");
        if (pageSize is < 1 or > EventSearchCriteria.MaxPageSize) errors.Add("pageSize", $"pageSize deve estar entre 1 e {EventSearchCriteria.MaxPageSize}.");

        if (errors.Any) return errors;
        return new EventSearchCriteria(category, status, q.From?.UtcDateTime, q.To?.UtcDateTime, near, page, pageSize);
    }

    private static T? Invalid<T>(ValidationErrors errors, string field, string message) where T : struct
    {
        errors.Add(field, message);
        return null;
    }
}

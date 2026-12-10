using PlanetaryPulse.Domain.Areas;
using PlanetaryPulse.Domain.Geo;
using PlanetaryPulse.Infrastructure.Queries;

namespace PlanetaryPulse.Api.Endpoints;

public sealed record CreateMonitoredAreaRequest(string? Name, string? Kind, double? Latitude, double? Longitude, double? RadiusKm);

public union CreateAreaValidation(CreateAreaCommand, ValidationErrors);

public static class AreaEndpoints
{
    public static RouteGroupBuilder MapAreaEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/monitored-areas").WithTags("Monitored areas");

        group.MapPost("/", async (CreateMonitoredAreaRequest request, AreaService areas, CancellationToken ct) =>
                Validate(request) switch
                {
                    CreateAreaCommand command => CreatedAt(await areas.CreateAsync(command, ct)),
                    ValidationErrors errors => Results.ValidationProblem(errors.ToDictionary()),
                })
            .WithName("CreateMonitoredArea")
            .WithSummary("Cadastra uma área de interesse (centro + raio) e já cruza com os eventos abertos")
            .Produces<MonitoredAreaDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        group.MapPut("/{id:guid}", async (Guid id, CreateMonitoredAreaRequest request, AreaService areas, CancellationToken ct) =>
                Validate(request) switch
                {
                    CreateAreaCommand command => await areas.UpdateAsync(
                            new UpdateAreaCommand(id, command.Name, command.Kind, command.Region), ct) is { } updated
                        ? Results.Ok(updated)
                        : Results.NotFound(),
                    ValidationErrors errors => Results.ValidationProblem(errors.ToDictionary()),
                })
            .WithName("UpdateMonitoredArea")
            .WithSummary("Edita nome, tipo, centro ou raio da área e reavalia os impactos")
            .Produces<MonitoredAreaDto>()
            .Produces(StatusCodes.Status404NotFound)
            .ProducesValidationProblem();

        group.MapGet("/", async (AreaService areas, CancellationToken ct) => Results.Ok(await areas.ListAsync(ct)))
            .WithName("ListMonitoredAreas")
            .WithSummary("Lista as áreas monitoradas com a contagem de impactos ativos")
            .Produces<IReadOnlyList<MonitoredAreaDto>>();

        group.MapDelete("/{id:guid}", async (Guid id, AreaService areas, CancellationToken ct) =>
                await areas.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .WithName("DeleteMonitoredArea")
            .WithSummary("Remove a área monitorada e as correspondências dela")
            .Produces(StatusCodes.Status204NoContent)
            .Produces(StatusCodes.Status404NotFound);

        group.MapGet("/{id:guid}/impacts", async (Guid id, AreaService areas, CancellationToken ct) =>
                await areas.GetImpactsAsync(id, ct) is { } impacts ? Results.Ok(impacts) : Results.NotFound())
            .WithName("GetAreaImpacts")
            .WithSummary("Eventos ativos próximos ou sobrepostos à área, por severidade e distância")
            .Produces<AreaImpactsDto>()
            .Produces(StatusCodes.Status404NotFound);

        return api;
    }

    private static IResult CreatedAt(MonitoredAreaDto created) =>
        Results.Created($"/api/v1/monitored-areas/{created.Id}", created);

    internal static CreateAreaValidation Validate(CreateMonitoredAreaRequest request)
    {
        var errors = new ValidationErrors();

        if (string.IsNullOrWhiteSpace(request.Name))
            errors.Add("name", "O nome é obrigatório.");
        else if (request.Name.Trim().Length > MonitoredArea.MaxNameLength)
            errors.Add("name", $"Máximo de {MonitoredArea.MaxNameLength} caracteres.");

        var kind = AreaKind.Other;
        var hasInvalidKind = !string.IsNullOrWhiteSpace(request.Kind) &&
                             (!Enum.TryParse(request.Kind, ignoreCase: true, out kind) || !Enum.IsDefined(kind));
        if (hasInvalidKind)
        {
            var acceptedKinds = Enum.GetNames<AreaKind>().Select(kindName => kindName.ToLowerInvariant());
            errors.Add("kind", $"Tipo inválido. Valores aceitos: {string.Join(", ", acceptedKinds)}.");
        }

        if (request.Latitude is null)
            errors.Add("latitude", "Obrigatório.");
        else if (request.Latitude is < -90 or > 90)
            errors.Add("latitude", "Deve estar entre -90 e 90.");

        if (request.Longitude is null)
            errors.Add("longitude", "Obrigatório.");
        else if (request.Longitude is < -180 or > 180)
            errors.Add("longitude", "Deve estar entre -180 e 180.");

        if (request.RadiusKm is null)
            errors.Add("radiusKm", "Obrigatório.");
        else if (request.RadiusKm is not (> 0 and <= GeoRadius.MaxRadiusKm))
            errors.Add("radiusKm", $"Deve ser > 0 e ≤ {GeoRadius.MaxRadiusKm}.");

        if (errors.Any)
            return errors;

        var center = new GeoCoordinate(request.Latitude!.Value, request.Longitude!.Value);
        return new CreateAreaCommand(request.Name!.Trim(), kind, new GeoRadius(center, request.RadiusKm!.Value));
    }
}

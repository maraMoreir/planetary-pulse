using Microsoft.Extensions.Diagnostics.HealthChecks;
using PlanetaryPulse.Infrastructure.Persistence;
using PlanetaryPulse.Infrastructure.Queries;

namespace PlanetaryPulse.Api.Endpoints;

public static class SystemEndpoints
{
    public static RouteGroupBuilder MapCatalogEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/categories", async (EventQueries queries, CancellationToken ct) => Results.Ok(await queries.GetCategoriesAsync(ct)))
            .WithTags("Catalog")
            .WithName("ListCategories")
            .WithSummary("Catálogo de categorias normalizadas com contagem de eventos (cacheado)")
            .Produces<IReadOnlyList<CategoryStatsDto>>();

        api.MapGet("/sync/status", async (EventQueries queries, CancellationToken ct) =>
                await queries.GetLatestSyncAsync(ct) is { } status ? Results.Ok(status) : Results.NoContent())
            .WithTags("Sync")
            .WithName("GetSyncStatus")
            .WithSummary("Resultado do último ciclo de sincronização com a EONET")
            .Produces<SyncStatusDto>()
            .Produces(StatusCodes.Status204NoContent);

        return api;
    }
}

internal sealed class DatabaseHealthCheck(PulseDbContext dbContext) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await dbContext.Database.CanConnectAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Banco indisponível.");
}

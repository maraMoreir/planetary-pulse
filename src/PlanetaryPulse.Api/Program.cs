using System.Text.Json;
using System.Text.Json.Serialization;
using OpenTelemetry.Metrics;
using PlanetaryPulse.Api;
using PlanetaryPulse.Api.Endpoints;
using PlanetaryPulse.Infrastructure;
using PlanetaryPulse.Infrastructure.Observability;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPlanetaryPulseInfrastructure(builder.Configuration);

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics
    .AddMeter(PulseMetrics.MeterName)
    .AddAspNetCoreInstrumentation()
    .AddHttpClientInstrumentation()
    .AddPrometheusExporter());

var app = builder.Build();

await app.Services.EnsurePulseDatabaseAsync();

app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapOpenApi();
app.MapScalarApiReference(o => o.WithTitle("Planetary Pulse API")); // documentação interativa em /scalar/v1

// Frontend (wwwroot): painel com o globo em "/"
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapHealthChecks("/health");
app.MapPrometheusScrapingEndpoint("/metrics");

var api = app.MapGroup("/api/v1");
api.MapEventEndpoints();
api.MapAreaEndpoints();
api.MapCatalogEndpoints();

app.Run();

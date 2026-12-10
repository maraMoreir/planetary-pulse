using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using PlanetaryPulse.Infrastructure.Eonet;
using PlanetaryPulse.Infrastructure.Queries;
using PlanetaryPulse.Infrastructure.Sync;
using PlanetaryPulse.Tests.Fixtures;

namespace PlanetaryPulse.Tests.Api;

public sealed class ApiTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly PulseApiFactory _factory = new();
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        _factory.Eonet.Open = [.. FixtureLoader.LoadOpenEvents()];
        _http = _factory.CreateClient();
        await Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _http.Dispose();
        _factory.Dispose();
        return Task.CompletedTask;
    }

    private Task<T?> Get<T>(string url) => _http.GetFromJsonAsync<T>(url, Json);

    [Fact]
    public async Task Sync_faz_upsert_registra_execucao_e_descarta_invalidos()
    {
        var run = await _factory.SyncAsync();

        Assert.Equal(SyncRunStatus.Succeeded, run.Status);
        Assert.Equal(6, run.Fetched);
        Assert.Equal(5, run.Created);
        Assert.Equal(1, run.Rejected);

        var again = await _factory.SyncAsync();
        Assert.Equal(0, again.Created);
        Assert.Equal(5, again.Unchanged);

        var status = await Get<SyncStatusDto>("/api/v1/sync/status");
        Assert.Equal("Succeeded", status!.Status);
    }

    [Fact]
    public async Task Busca_filtra_por_categoria_status_e_pagina()
    {
        await _factory.SyncAsync();

        var all = await Get<PagedResult<EventSummaryDto>>("/api/v1/events?pageSize=2");
        Assert.Equal(5, all!.TotalCount);
        Assert.Equal(2, all.Items.Count);
        Assert.Equal(3, all.TotalPages);
        Assert.Equal("EONET_25063", all.Items[0].Id); // mais recente primeiro

        var storms = await Get<PagedResult<EventSummaryDto>>("/api/v1/events?category=severe-storms&status=open");
        var storm = Assert.Single(storms!.Items);
        Assert.Equal("severe-storms", storm.Category.Code);
        Assert.Equal(70, storm.LatestMagnitude!.Value);

        var closed = await Get<PagedResult<EventSummaryDto>>("/api/v1/events?status=closed");
        Assert.Equal(0, closed!.TotalCount);

        var window = await Get<PagedResult<EventSummaryDto>>("/api/v1/events?from=2026-10-04T00:00:00Z&to=2026-10-06T00:00:00Z");
        Assert.Equal("EONET_25117", Assert.Single(window!.Items).Id);
    }

    [Fact]
    public async Task Mapa_retorna_todos_os_eventos_filtrados_sem_paginacao()
    {
        await _factory.SyncAsync();

        var all = await Get<List<MapEventDto>>("/api/v1/events/map?status=all&pageSize=1");
        Assert.Equal(5, all!.Count);
        var storm = all.Single(e => e.Id == "EONET_25063");
        Assert.Equal("severe-storms", storm.Category);
        Assert.Equal(23.3, storm.Latitude);
        Assert.Equal(70, storm.Magnitude);
        Assert.True(storm.FirstObservedAt < storm.LastObservedAt);

        var fires = await Get<List<MapEventDto>>("/api/v1/events/map?category=wildfires");
        Assert.Equal("EONET_25117", Assert.Single(fires!).Id);
    }

    [Fact]
    public async Task Raiz_serve_o_painel_web()
    {
        var html = await _http.GetStringAsync("/");
        Assert.Contains("PLANETARY", html);
        Assert.Contains("tesseract", html);
    }

    [Fact]
    public async Task Busca_por_proximidade_ordena_por_distancia()
    {
        await _factory.SyncAsync();

        // Porto Alegre: a inundação (polígono, centróide ~ -30.0, -51.25) está a poucos km.
        var near = await Get<PagedResult<EventSummaryDto>>("/api/v1/events?lat=-30.03&lon=-51.23&radiusKm=100");
        var flood = Assert.Single(near!.Items);
        Assert.Equal("EONET_25050", flood.Id);
        Assert.InRange(flood.DistanceKm!.Value, 0, 10);

        // Raio grande sobre o Golfo do México pega só o furacão.
        var gulf = await Get<PagedResult<EventSummaryDto>>("/api/v1/events?lat=25&lon=-90&radiusKm=500");
        Assert.Equal("EONET_25063", Assert.Single(gulf!.Items).Id);
    }

    [Fact]
    public async Task Filtros_invalidos_retornam_400_com_erros_por_campo()
    {
        var response = await _http.GetAsync("/api/v1/events?category=meteoros&status=x&lat=10&page=0&pageSize=500");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var errors = problem.GetProperty("errors");
        foreach (var field in new[] { "category", "status", "radiusKm", "page", "pageSize" })
            Assert.True(errors.TryGetProperty(field, out _), $"faltou erro para {field}");
    }

    [Fact]
    public async Task Detalhes_trazem_geometrias_em_geojson_e_historico()
    {
        await _factory.SyncAsync();

        var details = await Get<EventDetailsDto>("/api/v1/events/EONET_25063");
        Assert.Equal(2, details!.Geometries.Count);
        Assert.Equal("Point", details.Geometries[0].Type);
        var coordinates = (JsonElement)details.Geometries[^1].Coordinates;
        Assert.Equal(-91.2, coordinates[0].GetDouble()); // [lon, lat]
        Assert.Equal(23.3, coordinates[1].GetDouble());
        Assert.Contains(details.History, h => h.Kind == PlanetaryPulse.Domain.Events.EventUpdateKind.Created);
        Assert.Equal("NOAA_NHC", Assert.Single(details.Sources).Id);

        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/v1/events/EONET_404")).StatusCode);
    }

    [Fact]
    public async Task Area_nova_cruza_com_eventos_abertos_e_atualiza_com_o_sync()
    {
        await _factory.SyncAsync();

        var create = await _http.PostAsJsonAsync("/api/v1/monitored-areas",
            new { name = "Porto Alegre", kind = "city", latitude = -30.03, longitude = -51.23, radiusKm = 50 });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var area = (await create.Content.ReadFromJsonAsync<MonitoredAreaDto>(Json))!;
        Assert.Equal(1, area.ActiveImpacts);
        Assert.Equal($"/api/v1/monitored-areas/{area.Id}", create.Headers.Location!.OriginalString);

        var impacts = await Get<AreaImpactsDto>($"/api/v1/monitored-areas/{area.Id}/impacts");
        var impact = Assert.Single(impacts!.Impacts);
        Assert.Equal("EONET_25050", impact.Event.Id);
        Assert.Equal(PlanetaryPulse.Domain.Impacts.ImpactSeverity.Critical, impact.Severity); // dentro do polígono

        // A inundação é encerrada na EONET: o próximo sync resolve o impacto e invalida o cache.
        var flood = _factory.Eonet.Open.Single(e => e.Id == "EONET_25050");
        _factory.Eonet.Open.Remove(flood);
        _factory.Eonet.Closed = [flood with { Closed = new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero) }];

        var run = await _factory.SyncAsync();
        Assert.Equal(1, run.ImpactsResolved);

        var after = await Get<AreaImpactsDto>($"/api/v1/monitored-areas/{area.Id}/impacts");
        Assert.Empty(after!.Impacts);
        var details = await Get<EventDetailsDto>("/api/v1/events/EONET_25050");
        Assert.Equal(PlanetaryPulse.Domain.Events.EventStatus.Closed, details!.Status);
        Assert.Contains(details.History, h => h.Kind == PlanetaryPulse.Domain.Events.EventUpdateKind.Closed);

        var areas = await Get<List<MonitoredAreaDto>>("/api/v1/monitored-areas");
        Assert.Equal(0, Assert.Single(areas!).ActiveImpacts);

        Assert.Equal(HttpStatusCode.NoContent, (await _http.DeleteAsync($"/api/v1/monitored-areas/{area.Id}")).StatusCode);
        Assert.Empty((await Get<List<MonitoredAreaDto>>("/api/v1/monitored-areas"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.DeleteAsync($"/api/v1/monitored-areas/{area.Id}")).StatusCode);
    }

    [Fact]
    public async Task Sync_cruza_evento_novo_com_area_existente()
    {
        var create = await _http.PostAsJsonAsync("/api/v1/monitored-areas",
            new { name = "Plataforma no Golfo", kind = "facility", latitude = 23.0, longitude = -91.0, radiusKm = 200 });
        var area = (await create.Content.ReadFromJsonAsync<MonitoredAreaDto>(Json))!;
        Assert.Equal(0, area.ActiveImpacts); // ainda não há eventos

        var run = await _factory.SyncAsync();
        Assert.Equal(1, run.ImpactsMatched);

        var impacts = await Get<AreaImpactsDto>($"/api/v1/monitored-areas/{area.Id}/impacts");
        var impact = Assert.Single(impacts!.Impacts);
        Assert.Equal("EONET_25063", impact.Event.Id);
        // ~40 km do centro (≤ 25% de 200 km) → Crítica
        Assert.InRange(impact.DistanceKm, 30, 50);
        Assert.Equal(PlanetaryPulse.Domain.Impacts.ImpactSeverity.Critical, impact.Severity);
    }

    [Fact]
    public async Task Sync_envia_alerta_por_webhook_para_impacto_novo()
    {
        await _http.PostAsJsonAsync("/api/v1/monitored-areas",
            new { name = "Plataforma no Golfo", kind = "facility", latitude = 23.0, longitude = -91.0, radiusKm = 200 });
        Assert.Empty(_factory.Webhook.Requests); // cadastrar não alerta

        await _factory.SyncAsync();

        var (url, body) = Assert.Single(_factory.Webhook.Requests);
        Assert.Equal("https://hooks.test/pulse", url.ToString());
        var json = JsonDocument.Parse(body).RootElement;
        Assert.Equal("area.impact", json.GetProperty("type").GetString());
        Assert.Equal("critical", json.GetProperty("severity").GetString());
        Assert.Equal("EONET_25063", json.GetProperty("event").GetProperty("id").GetString());
        Assert.Contains("Plataforma no Golfo", json.GetProperty("text").GetString());

        await _factory.SyncAsync(); // nada novo → nenhum alerta extra
        Assert.Single(_factory.Webhook.Requests);
    }

    [Fact]
    public async Task Editar_area_reavalia_impactos()
    {
        await _factory.SyncAsync();
        var create = await _http.PostAsJsonAsync("/api/v1/monitored-areas",
            new { name = "Porto Alegre", kind = "city", latitude = -30.03, longitude = -51.23, radiusKm = 50 });
        var area = (await create.Content.ReadFromJsonAsync<MonitoredAreaDto>(Json))!;
        Assert.Equal(1, area.ActiveImpacts);

        // Move a área para longe da inundação: o impacto deve ser resolvido.
        var moved = await _http.PutAsJsonAsync($"/api/v1/monitored-areas/{area.Id}",
            new { name = "Porto Alegre (zona norte)", kind = "city", latitude = -20.0, longitude = -51.23, radiusKm = 50 });
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        var updated = (await moved.Content.ReadFromJsonAsync<MonitoredAreaDto>(Json))!;
        Assert.Equal("Porto Alegre (zona norte)", updated.Name);
        Assert.Equal(0, updated.ActiveImpacts);
        Assert.Empty((await Get<AreaImpactsDto>($"/api/v1/monitored-areas/{area.Id}/impacts"))!.Impacts);

        // Volta: o impacto é reativado.
        var back = await _http.PutAsJsonAsync($"/api/v1/monitored-areas/{area.Id}",
            new { name = "Porto Alegre", kind = "city", latitude = -30.03, longitude = -51.23, radiusKm = 50 });
        Assert.Equal(1, (await back.Content.ReadFromJsonAsync<MonitoredAreaDto>(Json))!.ActiveImpacts);

        Assert.Equal(HttpStatusCode.NotFound, (await _http.PutAsJsonAsync($"/api/v1/monitored-areas/{Guid.NewGuid()}",
            new { name = "x", kind = "city", latitude = 0, longitude = 0, radiusKm = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _http.PutAsJsonAsync($"/api/v1/monitored-areas/{area.Id}",
            new { name = "", latitude = 0, longitude = 0, radiusKm = 10 })).StatusCode);
    }

    [Fact]
    public async Task Clima_do_evento_vem_da_nasa_power_com_resumo()
    {
        await _factory.SyncAsync();

        var climate = await Get<PlanetaryPulse.Infrastructure.Climate.ClimateContextDto>("/api/v1/events/EONET_25117/climate");

        Assert.Equal(7, climate!.Days.Count);
        Assert.Equal(new DateOnly(2026, 10, 5), climate.End); // termina na última observação do incêndio
        Assert.Equal(new DateOnly(2026, 9, 29), climate.Start);
        Assert.Null(climate.Days[0].PrecipitationMm);          // -999 = sem dado
        Assert.Equal(15, climate.Summary.TotalPrecipitationMm); // 6 dias × 2,5 mm
        Assert.Equal(23, climate.Summary.AvgTemperatureC);
        Assert.Equal(34, climate.Summary.MaxTemperatureC);
        Assert.Equal((41.02, -115.21), (_factory.Power.LastRequest!.Value.Lat, _factory.Power.LastRequest.Value.Lon));

        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/v1/events/EONET_404/climate")).StatusCode);
    }

    [Fact]
    public async Task Clima_indisponivel_retorna_503()
    {
        await _factory.SyncAsync();
        _factory.Power.Failure = new HttpRequestException("POWER fora do ar");

        var response = await _http.GetAsync("/api/v1/events/EONET_24990/climate");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Cadastro_de_area_invalida_retorna_400()
    {
        var response = await _http.PostAsJsonAsync("/api/v1/monitored-areas",
            new { name = "", kind = "planeta", latitude = 100, radiusKm = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        foreach (var field in new[] { "name", "kind", "latitude", "longitude", "radiusKm" })
            Assert.True(errors.TryGetProperty(field, out _), $"faltou erro para {field}");

        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync($"/api/v1/monitored-areas/{Guid.NewGuid()}/impacts")).StatusCode);
    }

    [Fact]
    public async Task Catalogo_de_categorias_e_invalidado_apos_sync()
    {
        var before = await Get<List<CategoryStatsDto>>("/api/v1/categories");
        Assert.All(before!, c => Assert.Equal(0, c.OpenEvents));

        await _factory.SyncAsync();

        var after = await Get<List<CategoryStatsDto>>("/api/v1/categories");
        Assert.Equal(1, after!.Single(c => c.Code == "wildfires").OpenEvents);
        Assert.Equal(1, after!.Single(c => c.Code == "ice-snow").OpenEvents);
    }

    [Fact]
    public async Task Metricas_de_sync_sao_expostas_no_formato_prometheus()
    {
        await _http.PostAsJsonAsync("/api/v1/monitored-areas",
            new { name = "Plataforma", kind = "facility", latitude = 23.0, longitude = -91.0, radiusKm = 200 });
        await _factory.SyncAsync();

        var metrics = await _http.GetStringAsync("/metrics");
        Assert.Contains("eonet_events_upserted_total", metrics);
        Assert.Contains("area_impacts_matched_total", metrics);
        Assert.Contains("eonet_sync_duration_seconds", metrics);
    }

    [Fact]
    public async Task Falha_da_eonet_registra_execucao_com_erro_sem_derrubar_a_api()
    {
        _factory.Eonet.Failure = new HttpRequestException("EONET fora do ar");

        var run = await _factory.SyncAsync();
        Assert.Equal(SyncRunStatus.Failed, run.Status);
        Assert.Contains("EONET fora do ar", run.Error);

        Assert.Equal("Healthy", await _http.GetStringAsync("/health"));
        var status = await Get<SyncStatusDto>("/api/v1/sync/status");
        Assert.Equal("Failed", status!.Status);
    }
}

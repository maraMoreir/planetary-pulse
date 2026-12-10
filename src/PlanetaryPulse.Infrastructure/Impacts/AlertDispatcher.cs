using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlanetaryPulse.Domain.Impacts;
using PlanetaryPulse.Infrastructure.Observability;

namespace PlanetaryPulse.Infrastructure.Impacts;

public sealed class AlertOptions
{
    public const string Section = "Alerts";

    /// <summary>URLs que recebem um POST JSON a cada novo impacto. Vazio desliga os alertas.</summary>
    public string[] WebhookUrls { get; set; } = [];

    /// <summary>Severidade mínima para alertar (low, moderate, high, critical).</summary>
    public ImpactSeverity MinimumSeverity { get; set; } = ImpactSeverity.Moderate;

    /// <summary>Máximo de alertas individuais por ciclo; o excedente vira um resumo.</summary>
    public int MaxAlertsPerCycle { get; set; } = 20;
}

/// <summary>
/// Envia alertas de novos impactos por webhook. O payload traz campos estruturados e também
/// <c>text</c> (Slack) e <c>content</c> (Discord), então funciona direto nesses serviços.
/// Falhas são registradas em log e métrica, sem interromper a sincronização.
/// </summary>
public sealed class AlertDispatcher(
    IHttpClientFactory httpFactory,
    IOptionsMonitor<AlertOptions> options,
    PulseMetrics metrics,
    ILogger<AlertDispatcher> logger)
{
    public const string HttpClientName = "alerts";

    private static readonly Dictionary<ImpactSeverity, string> SeverityPt = new()
    {
        [ImpactSeverity.Low] = "baixa",
        [ImpactSeverity.Moderate] = "moderada",
        [ImpactSeverity.High] = "alta",
        [ImpactSeverity.Critical] = "crítica",
    };

    public async Task DispatchAsync(IReadOnlyList<ImpactAlert> alerts, CancellationToken ct)
    {
        var o = options.CurrentValue;
        var urls = o.WebhookUrls.Where(u => Uri.TryCreate(u, UriKind.Absolute, out _)).ToArray();
        if (urls.Length == 0 || alerts.Count == 0) return;

        var relevant = alerts.Where(a => a.Severity >= o.MinimumSeverity)
            .OrderByDescending(a => a.Severity).ThenBy(a => a.DistanceKm).ToList();
        if (relevant.Count == 0) return;

        var payloads = relevant.Take(o.MaxAlertsPerCycle).Select(ToPayload).ToList();
        if (relevant.Count > o.MaxAlertsPerCycle)
        {
            var rest = relevant.Count - o.MaxAlertsPerCycle;
            var text = $"Planetary Pulse: mais {rest} novo(s) impacto(s) neste ciclo. Veja o painel para a lista completa.";
            payloads.Add(new { type = "area.impact.summary", count = rest, text, content = text });
        }

        var http = httpFactory.CreateClient(HttpClientName);
        foreach (var url in urls)
        foreach (var payload in payloads)
        {
            try
            {
                using var response = await http.PostAsJsonAsync(url, payload, ct);
                response.EnsureSuccessStatusCode();
                metrics.AlertSent(success: true);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                metrics.AlertSent(success: false);
                logger.LogWarning(ex, "Falha ao enviar alerta para o webhook {Host}", new Uri(url).Host);
            }
        }
    }

    private static object ToPayload(ImpactAlert a)
    {
        var text = $"⚠ Impacto {SeverityPt[a.Severity]} em \"{a.AreaName}\": {a.EventTitle} a {a.DistanceKm:0.#} km.";
        return new
        {
            type = "area.impact",
            severity = a.Severity.ToString().ToLowerInvariant(),
            distanceKm = a.DistanceKm,
            detectedAt = a.DetectedAt,
            area = new { id = a.AreaId, name = a.AreaName },
            @event = new { id = a.EventId, title = a.EventTitle, category = a.Category },
            text,
            content = text,
        };
    }
}

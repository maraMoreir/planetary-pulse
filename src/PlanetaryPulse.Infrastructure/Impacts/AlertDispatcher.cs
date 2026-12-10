using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlanetaryPulse.Domain.Impacts;
using PlanetaryPulse.Infrastructure.Observability;

namespace PlanetaryPulse.Infrastructure.Impacts;

public sealed class AlertOptions
{
    public const string Section = "Alerts";

    public string[] WebhookUrls { get; set; } = [];

    public ImpactSeverity MinimumSeverity { get; set; } = ImpactSeverity.Moderate;

    public int MaxAlertsPerCycle { get; set; } = 20;
}

/// <summary>
/// Envia alertas de novos impactos por webhook. O payload traz <c>text</c> (Slack) e <c>content</c> (Discord)
/// além dos campos estruturados. Falhas vão para log e métrica sem interromper a sincronização.
/// </summary>
public sealed class AlertDispatcher(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<AlertOptions> options,
    PulseMetrics metrics,
    ILogger<AlertDispatcher> logger)
{
    public const string HttpClientName = "alerts";

    private static readonly Dictionary<ImpactSeverity, string> SeverityLabels = new()
    {
        [ImpactSeverity.Low] = "baixa",
        [ImpactSeverity.Moderate] = "moderada",
        [ImpactSeverity.High] = "alta",
        [ImpactSeverity.Critical] = "crítica",
    };

    public async Task DispatchAsync(IReadOnlyList<ImpactAlert> alerts, CancellationToken ct)
    {
        var alertOptions = options.CurrentValue;
        var webhookUrls = alertOptions.WebhookUrls.Where(url => Uri.TryCreate(url, UriKind.Absolute, out _)).ToArray();
        if (webhookUrls.Length == 0 || alerts.Count == 0)
            return;

        var relevantAlerts = alerts
            .Where(alert => alert.Severity >= alertOptions.MinimumSeverity)
            .OrderByDescending(alert => alert.Severity)
            .ThenBy(alert => alert.DistanceKm)
            .ToList();
        if (relevantAlerts.Count == 0)
            return;

        var payloads = BuildPayloads(relevantAlerts, alertOptions.MaxAlertsPerCycle);
        var httpClient = httpClientFactory.CreateClient(HttpClientName);
        foreach (var url in webhookUrls)
        foreach (var payload in payloads)
            await SendAsync(httpClient, url, payload, ct);
    }

    private static List<object> BuildPayloads(IReadOnlyList<ImpactAlert> alerts, int maxAlerts)
    {
        var payloads = alerts.Take(maxAlerts).Select(ToPayload).ToList();
        if (alerts.Count > maxAlerts)
        {
            var remainingCount = alerts.Count - maxAlerts;
            var text = $"Planetary Pulse: mais {remainingCount} novo(s) impacto(s) neste ciclo. Veja o painel para a lista completa.";
            payloads.Add(new { type = "area.impact.summary", count = remainingCount, text, content = text });
        }

        return payloads;
    }

    private async Task SendAsync(HttpClient httpClient, string url, object payload, CancellationToken ct)
    {
        try
        {
            using var response = await httpClient.PostAsJsonAsync(url, payload, ct);
            response.EnsureSuccessStatusCode();
            metrics.AlertSent(success: true);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            metrics.AlertSent(success: false);
            logger.LogWarning(exception, "Falha ao enviar alerta para o webhook {Host}", new Uri(url).Host);
        }
    }

    private static object ToPayload(ImpactAlert alert)
    {
        var text = $"⚠ Impacto {SeverityLabels[alert.Severity]} em \"{alert.AreaName}\": {alert.EventTitle} a {alert.DistanceKm:0.#} km.";
        return new
        {
            type = "area.impact",
            severity = alert.Severity.ToString().ToLowerInvariant(),
            distanceKm = alert.DistanceKm,
            detectedAt = alert.DetectedAt,
            area = new { id = alert.AreaId, name = alert.AreaName },
            @event = new { id = alert.EventId, title = alert.EventTitle, category = alert.Category },
            text,
            content = text,
        };
    }
}

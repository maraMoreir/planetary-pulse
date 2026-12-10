using System.Diagnostics.Metrics;
using PlanetaryPulse.Domain.Impacts;

namespace PlanetaryPulse.Infrastructure.Observability;

/// <summary>
/// Métricas de sincronização. No exportador Prometheus os contadores recebem o sufixo <c>_total</c>
/// e o histograma a unidade: <c>eonet_events_upserted_total</c>, <c>area_impacts_matched_total</c>,
/// <c>eonet_sync_runs_total</c>, <c>eonet_sync_duration_seconds</c>.
/// </summary>
public sealed class PulseMetrics
{
    public const string MeterName = "PlanetaryPulse";

    private readonly Counter<long> _eventsUpserted;
    private readonly Counter<long> _impactsMatched;
    private readonly Counter<long> _syncRuns;
    private readonly Counter<long> _eventsRejected;
    private readonly Histogram<double> _syncDuration;
    private readonly Counter<long> _alertsSent;

    public PulseMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _eventsUpserted = meter.CreateCounter<long>("eonet_events_upserted", description: "Eventos da EONET criados ou atualizados.");
        _impactsMatched = meter.CreateCounter<long>("area_impacts_matched", description: "Novas correspondências evento × área monitorada.");
        _syncRuns = meter.CreateCounter<long>("eonet_sync_runs", description: "Ciclos de sincronização por resultado.");
        _eventsRejected = meter.CreateCounter<long>("eonet_events_rejected", description: "Eventos descartados na normalização.");
        _alertsSent = meter.CreateCounter<long>("impact_alerts_sent", description: "Alertas de impacto enviados por webhook.");
        _syncDuration = meter.CreateHistogram<double>("eonet_sync_duration", unit: "s", description: "Duração do ciclo de sincronização.");
    }

    public void EventUpserted(string operation, string category) =>
        _eventsUpserted.Add(1, new("operation", operation), new("category", category));

    public void ImpactMatched(ImpactSeverity severity) =>
        _impactsMatched.Add(1, new KeyValuePair<string, object?>("severity", severity.ToString().ToLowerInvariant()));

    public void EventRejected() => _eventsRejected.Add(1);

    public void AlertSent(bool success) =>
        _alertsSent.Add(1, new KeyValuePair<string, object?>("outcome", success ? "success" : "failure"));

    public void SyncCompleted(bool success, TimeSpan duration)
    {
        var outcome = new KeyValuePair<string, object?>("outcome", success ? "success" : "failure");
        _syncRuns.Add(1, outcome);
        _syncDuration.Record(duration.TotalSeconds, outcome);
    }
}

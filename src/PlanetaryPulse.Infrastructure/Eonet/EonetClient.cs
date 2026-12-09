using System.Net.Http.Json;

namespace PlanetaryPulse.Infrastructure.Eonet;

public interface IEonetClient
{
    /// <summary>Eventos abertos (todos) ou encerrados nos últimos <paramref name="days"/> dias.</summary>
    Task<IReadOnlyList<EonetEvent>> GetEventsAsync(EonetStatus status, int? days, CancellationToken ct);
}

public enum EonetStatus
{
    Open,
    Closed,
}

/// <summary>Cliente tipado da EONET. A resiliência (retry, timeout, circuit breaker) é configurada no HttpClient.</summary>
internal sealed class EonetClient(HttpClient http) : IEonetClient
{
    public async Task<IReadOnlyList<EonetEvent>> GetEventsAsync(EonetStatus status, int? days, CancellationToken ct)
    {
        var url = $"events?status={(status == EonetStatus.Open ? "open" : "closed")}";
        if (days is > 0) url += $"&days={days}";

        var response = await http.GetFromJsonAsync<EonetEventsResponse>(url, ct);
        return response?.Events ?? [];
    }
}

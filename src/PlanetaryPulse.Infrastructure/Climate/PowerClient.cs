using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace PlanetaryPulse.Infrastructure.Climate;

public sealed class PowerOptions
{
    public const string Section = "Power";

    [Required, Url]
    public string BaseUrl { get; set; } = "https://power.larc.nasa.gov/api/";
}

/// <summary>Séries diárias por parâmetro, indexadas pela data (yyyyMMdd). O valor -999 indica ausência de dado.</summary>
public sealed record PowerDailyResponse(IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> Parameters);

public interface IPowerClient
{
    Task<PowerDailyResponse> GetDailyAsync(double latitude, double longitude, DateOnly start, DateOnly end, CancellationToken ct);
}

internal sealed class PowerClient(HttpClient httpClient) : IPowerClient
{
    public const string Parameters = "T2M,T2M_MAX,T2M_MIN,PRECTOTCORR,RH2M,WS2M";

    public async Task<PowerDailyResponse> GetDailyAsync(double latitude, double longitude, DateOnly start, DateOnly end, CancellationToken ct)
    {
        var invariantCulture = CultureInfo.InvariantCulture;
        var url = $"temporal/daily/point?parameters={Parameters}&community=RE&format=JSON" +
                  $"&latitude={latitude.ToString("0.####", invariantCulture)}&longitude={longitude.ToString("0.####", invariantCulture)}" +
                  $"&start={start:yyyyMMdd}&end={end:yyyyMMdd}";

        var envelope = await httpClient.GetFromJsonAsync<Envelope>(url, ct)
            ?? throw new HttpRequestException("Resposta vazia da NASA POWER.");

        IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> parameters =
            envelope.Properties?.Parameter ?? new Dictionary<string, IReadOnlyDictionary<string, double>>();
        return new PowerDailyResponse(parameters);
    }

    private sealed record Envelope([property: JsonPropertyName("properties")] EnvelopeProperties? Properties);

    private sealed record EnvelopeProperties([property: JsonPropertyName("parameter")] Dictionary<string, IReadOnlyDictionary<string, double>>? Parameter);
}

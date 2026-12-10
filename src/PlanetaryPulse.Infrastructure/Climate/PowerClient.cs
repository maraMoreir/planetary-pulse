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

/// <summary>Série diária de um parâmetro: data (yyyyMMdd) → valor; -999 indica ausência de dado.</summary>
public sealed record PowerDailyResponse(IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> Parameters);

public interface IPowerClient
{
    Task<PowerDailyResponse> GetDailyAsync(double latitude, double longitude, DateOnly start, DateOnly end, CancellationToken ct);
}

/// <summary>Cliente da API NASA POWER (dados meteorológicos diários por ponto).</summary>
internal sealed class PowerClient(HttpClient http) : IPowerClient
{
    public const string Parameters = "T2M,T2M_MAX,T2M_MIN,PRECTOTCORR,RH2M,WS2M";

    public async Task<PowerDailyResponse> GetDailyAsync(double latitude, double longitude, DateOnly start, DateOnly end, CancellationToken ct)
    {
        var inv = CultureInfo.InvariantCulture;
        var url = $"temporal/daily/point?parameters={Parameters}&community=RE&format=JSON" +
                  $"&latitude={latitude.ToString("0.####", inv)}&longitude={longitude.ToString("0.####", inv)}" +
                  $"&start={start:yyyyMMdd}&end={end:yyyyMMdd}";

        var body = await http.GetFromJsonAsync<Envelope>(url, ct) ?? throw new HttpRequestException("Resposta vazia da NASA POWER.");
        return new PowerDailyResponse((IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>>?)body.Properties?.Parameter ?? new Dictionary<string, IReadOnlyDictionary<string, double>>());
    }

    private sealed record Envelope([property: JsonPropertyName("properties")] Props? Properties);

    private sealed record Props([property: JsonPropertyName("parameter")] Dictionary<string, IReadOnlyDictionary<string, double>>? Parameter);
}

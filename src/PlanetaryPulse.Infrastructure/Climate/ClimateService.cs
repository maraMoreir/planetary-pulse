using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using PlanetaryPulse.Infrastructure.Persistence;

namespace PlanetaryPulse.Infrastructure.Climate;

public sealed record ClimateDayDto(
    DateOnly Date, double? TemperatureC, double? TemperatureMaxC, double? TemperatureMinC,
    double? PrecipitationMm, double? HumidityPct, double? WindMs);

public sealed record ClimateSummaryDto(
    double? AvgTemperatureC, double? MaxTemperatureC, double? TotalPrecipitationMm, double? AvgHumidityPct, double? AvgWindMs);

public sealed record ClimateContextDto(
    string Source, double Latitude, double Longitude, DateOnly Start, DateOnly End,
    ClimateSummaryDto Summary, IReadOnlyList<ClimateDayDto> Days);

/// <summary>
/// Contexto climático do local do evento: 7 dias de dados diários da NASA POWER terminando na última
/// observação do evento (a POWER publica com alguns dias de atraso, então a janela termina no máximo há 3 dias).
/// </summary>
public sealed class ClimateService(PulseDbContext db, IPowerClient power, HybridCache cache, TimeProvider clock)
{
    private const int WindowDays = 7;
    private const int PublicationLagDays = 3;

    private static readonly HybridCacheEntryOptions CacheOptions = new()
    {
        Expiration = TimeSpan.FromHours(12),
        LocalCacheExpiration = TimeSpan.FromHours(1),
    };

    public async Task<ClimateContextDto?> GetForEventAsync(string eventId, CancellationToken ct)
    {
        var e = await db.Events.AsNoTracking()
            .Where(x => x.Id == eventId)
            .Select(x => new { x.LatestLatitude, x.LatestLongitude, x.LastObservedAt })
            .FirstOrDefaultAsync(ct);
        if (e is null) return null;

        var latestAvailable = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-PublicationLagDays);
        var end = DateOnly.FromDateTime(e.LastObservedAt) is var observed && observed < latestAvailable ? observed : latestAvailable;
        var start = end.AddDays(-(WindowDays - 1));
        var (lat, lon) = (Math.Round(e.LatestLatitude, 2), Math.Round(e.LatestLongitude, 2));

        return await cache.GetOrCreateAsync($"climate:v1:{lat}:{lon}:{end:yyyyMMdd}", async token =>
        {
            var data = await power.GetDailyAsync(lat, lon, start, end, token);
            return Build(lat, lon, start, end, data);
        }, CacheOptions, cancellationToken: ct);
    }

    internal static ClimateContextDto Build(double lat, double lon, DateOnly start, DateOnly end, PowerDailyResponse data)
    {
        double? Value(string parameter, DateOnly day) =>
            data.Parameters.TryGetValue(parameter, out var series) && series.TryGetValue(day.ToString("yyyyMMdd"), out var v) && v > -990
                ? Math.Round(v, 2)
                : null;

        var days = new List<ClimateDayDto>();
        for (var d = start; d <= end; d = d.AddDays(1))
            days.Add(new ClimateDayDto(d, Value("T2M", d), Value("T2M_MAX", d), Value("T2M_MIN", d),
                Value("PRECTOTCORR", d), Value("RH2M", d), Value("WS2M", d)));

        static double? Avg(IEnumerable<double?> values) => values.OfType<double>().ToList() is { Count: > 0 } l ? Math.Round(l.Average(), 1) : null;

        var summary = new ClimateSummaryDto(
            Avg(days.Select(x => x.TemperatureC)),
            days.Select(x => x.TemperatureMaxC).OfType<double>().DefaultIfEmpty(double.NaN).Max() is var max && !double.IsNaN(max) ? max : null,
            days.Select(x => x.PrecipitationMm).OfType<double>().ToList() is { Count: > 0 } p ? Math.Round(p.Sum(), 1) : null,
            Avg(days.Select(x => x.HumidityPct)),
            Avg(days.Select(x => x.WindMs)));

        return new ClimateContextDto("NASA POWER (diário, MERRA-2/GEOS)", lat, lon, start, end, summary, days);
    }
}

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
/// observação do evento. Como a POWER publica com atraso, a janela termina no máximo 3 dias antes de hoje.
/// </summary>
public sealed class ClimateService(PulseDbContext dbContext, IPowerClient powerClient, HybridCache cache, TimeProvider clock)
{
    private const int WindowDays = 7;
    private const int PublicationLagDays = 3;
    private const double MissingValueThreshold = -990;

    private static readonly HybridCacheEntryOptions CacheOptions = new()
    {
        Expiration = TimeSpan.FromHours(12),
        LocalCacheExpiration = TimeSpan.FromHours(1),
    };

    public async Task<ClimateContextDto?> GetForEventAsync(string eventId, CancellationToken ct)
    {
        var location = await dbContext.Events.AsNoTracking()
            .Where(naturalEvent => naturalEvent.Id == eventId)
            .Select(naturalEvent => new { naturalEvent.LatestLatitude, naturalEvent.LatestLongitude, naturalEvent.LastObservedAt })
            .FirstOrDefaultAsync(ct);
        if (location is null)
            return null;

        var latestAvailableDay = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-PublicationLagDays);
        var lastObservedDay = DateOnly.FromDateTime(location.LastObservedAt);
        var end = lastObservedDay < latestAvailableDay ? lastObservedDay : latestAvailableDay;
        var start = end.AddDays(-(WindowDays - 1));
        var latitude = Math.Round(location.LatestLatitude, 2);
        var longitude = Math.Round(location.LatestLongitude, 2);

        return await cache.GetOrCreateAsync($"climate:v1:{latitude}:{longitude}:{end:yyyyMMdd}", async cancellationToken =>
        {
            var response = await powerClient.GetDailyAsync(latitude, longitude, start, end, cancellationToken);
            return Build(latitude, longitude, start, end, response);
        }, CacheOptions, cancellationToken: ct);
    }

    internal static ClimateContextDto Build(double latitude, double longitude, DateOnly start, DateOnly end, PowerDailyResponse response)
    {
        double? ValueFor(string parameter, DateOnly day) =>
            response.Parameters.TryGetValue(parameter, out var series) &&
            series.TryGetValue(day.ToString("yyyyMMdd"), out var value) &&
            value > MissingValueThreshold
                ? Math.Round(value, 2)
                : null;

        var days = new List<ClimateDayDto>();
        for (var day = start; day <= end; day = day.AddDays(1))
        {
            days.Add(new ClimateDayDto(
                day,
                TemperatureC: ValueFor("T2M", day),
                TemperatureMaxC: ValueFor("T2M_MAX", day),
                TemperatureMinC: ValueFor("T2M_MIN", day),
                PrecipitationMm: ValueFor("PRECTOTCORR", day),
                HumidityPct: ValueFor("RH2M", day),
                WindMs: ValueFor("WS2M", day)));
        }

        var summary = new ClimateSummaryDto(
            AvgTemperatureC: Average(days.Select(climateDay => climateDay.TemperatureC)),
            MaxTemperatureC: Maximum(days.Select(climateDay => climateDay.TemperatureMaxC)),
            TotalPrecipitationMm: Total(days.Select(climateDay => climateDay.PrecipitationMm)),
            AvgHumidityPct: Average(days.Select(climateDay => climateDay.HumidityPct)),
            AvgWindMs: Average(days.Select(climateDay => climateDay.WindMs)));

        return new ClimateContextDto("NASA POWER (diário, MERRA-2/GEOS)", latitude, longitude, start, end, summary, days);
    }


    private static double? Average(IEnumerable<double?> values)
    {
        var available = values.OfType<double>().ToList();
        return available.Count > 0 ? Math.Round(available.Average(), 1) : null;
    }

    private static double? Maximum(IEnumerable<double?> values)
    {
        var available = values.OfType<double>().ToList();
        return available.Count > 0 ? available.Max() : null;
    }

    private static double? Total(IEnumerable<double?> values)
    {
        var available = values.OfType<double>().ToList();
        return available.Count > 0 ? Math.Round(available.Sum(), 1) : null;
    }
}

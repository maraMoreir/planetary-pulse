using System.Text.Json;
using PlanetaryPulse.Infrastructure.Eonet;

namespace PlanetaryPulse.Tests.Fixtures;

internal static class FixtureLoader
{
    public static IReadOnlyList<EonetEvent> LoadOpenEvents()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "eonet-open.json");
        return JsonSerializer.Deserialize<EonetEventsResponse>(File.ReadAllText(path))!.Events!;
    }
}

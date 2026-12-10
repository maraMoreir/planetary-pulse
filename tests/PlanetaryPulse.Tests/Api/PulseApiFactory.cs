using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PlanetaryPulse.Infrastructure.Climate;
using PlanetaryPulse.Infrastructure.Eonet;
using PlanetaryPulse.Infrastructure.Impacts;
using PlanetaryPulse.Infrastructure.Persistence;
using PlanetaryPulse.Infrastructure.Sync;

namespace PlanetaryPulse.Tests.Api;

public sealed class CapturingHandler : HttpMessageHandler
{
    public List<(Uri Url, string Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add((request.RequestUri!, await request.Content!.ReadAsStringAsync(ct)));
        return new HttpResponseMessage(HttpStatusCode.OK);
    }
}

public sealed class FakePowerClient : IPowerClient
{
    public Exception? Failure { get; set; }
    public (double Lat, double Lon, DateOnly Start, DateOnly End)? LastRequest { get; private set; }

    public Task<PowerDailyResponse> GetDailyAsync(double latitude, double longitude, DateOnly start, DateOnly end, CancellationToken ct)
    {
        if (Failure is not null)
            throw Failure;

        LastRequest = (latitude, longitude, start, end);

        IReadOnlyDictionary<string, double> Series(Func<int, double> valueForDay) =>
            Enumerable.Range(0, end.DayNumber - start.DayNumber + 1)
                .ToDictionary(dayIndex => start.AddDays(dayIndex).ToString("yyyyMMdd"), valueForDay);

        return Task.FromResult(new PowerDailyResponse(new Dictionary<string, IReadOnlyDictionary<string, double>>
        {
            ["T2M"] = Series(dayIndex => 20 + dayIndex),
            ["T2M_MAX"] = Series(dayIndex => 28 + dayIndex),
            ["T2M_MIN"] = Series(_ => 15),
            ["PRECTOTCORR"] = Series(dayIndex => dayIndex == 0 ? -999 : 2.5),
            ["RH2M"] = Series(_ => 60),
            ["WS2M"] = Series(_ => 3),
        }));
    }
}

public sealed class FakeEonetClient : IEonetClient
{
    public List<EonetEvent> Open { get; set; } = [];
    public List<EonetEvent> Closed { get; set; } = [];
    public Exception? Failure { get; set; }

    public Task<IReadOnlyList<EonetEvent>> GetEventsAsync(EonetStatus status, int? days, CancellationToken ct) =>
        Failure is not null
            ? Task.FromException<IReadOnlyList<EonetEvent>>(Failure)
            : Task.FromResult<IReadOnlyList<EonetEvent>>(status == EonetStatus.Open ? [.. Open] : [.. Closed]);
}

/// <summary>
/// API real com o worker desligado. Usa SQLite em arquivo temporário ou, se <c>PULSE_TEST_POSTGRES</c>
/// trouxer uma connection string, PostgreSQL num banco descartável.
/// </summary>
public sealed class PulseApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"pulse-tests-{Guid.NewGuid():N}.db");

    private readonly string _pgDatabase = $"pulse_tests_{Guid.NewGuid():N}";
    private static readonly string? PostgresBase = Environment.GetEnvironmentVariable("PULSE_TEST_POSTGRES");

    public FakeEonetClient Eonet { get; } = new();
    public CapturingHandler Webhook { get; } = new();
    public FakePowerClient Power { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        if (PostgresBase is { Length: > 0 } postgresConnection)
        {
            builder.UseSetting("Database:Provider", "Postgres");
            builder.UseSetting("ConnectionStrings:Pulse", $"{postgresConnection};Database={_pgDatabase}");
        }
        else
        {
            builder.UseSetting("Database:Provider", "Sqlite");
            builder.UseSetting("ConnectionStrings:Pulse", $"Data Source={_dbPath};Pooling=False");
        }

        builder.UseSetting("Sync:Enabled", "false");
        builder.UseSetting("Alerts:WebhookUrls:0", "https://hooks.test/pulse");
        builder.UseSetting("Alerts:MinimumSeverity", "Moderate");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEonetClient>();
            services.AddSingleton<IEonetClient>(Eonet);
            services.RemoveAll<IPowerClient>();
            services.AddSingleton<IPowerClient>(Power);
            services.AddHttpClient(AlertDispatcher.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => Webhook);
        });
    }

    public async Task<SyncRun> SyncAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<EventSyncService>().RunOnceAsync(CancellationToken.None))!;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && PostgresBase is { Length: > 0 } postgresConnection)
        {
            var options = new DbContextOptionsBuilder<PulseDbContext>().UseNpgsql($"{postgresConnection};Database={_pgDatabase}").Options;
            using var dbContext = new PulseDbContext(options);
            dbContext.Database.EnsureDeleted();
        }

        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
        }
    }
}

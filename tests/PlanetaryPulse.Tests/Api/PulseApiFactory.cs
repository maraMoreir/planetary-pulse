using Microsoft.EntityFrameworkCore;
using PlanetaryPulse.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PlanetaryPulse.Infrastructure.Eonet;
using PlanetaryPulse.Infrastructure.Sync;

namespace PlanetaryPulse.Tests.Api;

/// <summary>Captura os POSTs feitos aos webhooks de alerta.</summary>
public sealed class CapturingHandler : HttpMessageHandler
{
    public List<(Uri Url, string Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add((request.RequestUri!, await request.Content!.ReadAsStringAsync(ct)));
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
    }
}

/// <summary>NASA POWER falsa: devolve 22 °C de média e um dia sem dado (-999).</summary>
public sealed class FakePowerClient : PlanetaryPulse.Infrastructure.Climate.IPowerClient
{
    public Exception? Failure { get; set; }
    public (double Lat, double Lon, DateOnly Start, DateOnly End)? LastRequest { get; private set; }

    public Task<PlanetaryPulse.Infrastructure.Climate.PowerDailyResponse> GetDailyAsync(double latitude, double longitude, DateOnly start, DateOnly end, CancellationToken ct)
    {
        if (Failure is not null) throw Failure;
        LastRequest = (latitude, longitude, start, end);
        IReadOnlyDictionary<string, double> Series(Func<int, double> value) =>
            Enumerable.Range(0, end.DayNumber - start.DayNumber + 1).ToDictionary(i => start.AddDays(i).ToString("yyyyMMdd"), value);
        return Task.FromResult(new PlanetaryPulse.Infrastructure.Climate.PowerDailyResponse(new Dictionary<string, IReadOnlyDictionary<string, double>>
        {
            ["T2M"] = Series(i => 20 + i),
            ["T2M_MAX"] = Series(i => 28 + i),
            ["T2M_MIN"] = Series(i => 15),
            ["PRECTOTCORR"] = Series(i => i == 0 ? -999 : 2.5),
            ["RH2M"] = Series(i => 60),
            ["WS2M"] = Series(i => 3),
        }));
    }
}

/// <summary>EONET falsa, controlada pelo teste.</summary>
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
/// API real com worker desligado (o teste dispara o sync). Usa SQLite em arquivo temporário; se a variável
/// <c>PULSE_TEST_POSTGRES</c> trouxer uma connection string, roda contra PostgreSQL num banco descartável.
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
        if (PostgresBase is { Length: > 0 } pg)
        {
            builder.UseSetting("Database:Provider", "Postgres");
            builder.UseSetting("ConnectionStrings:Pulse", $"{pg};Database={_pgDatabase}");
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
            services.RemoveAll<PlanetaryPulse.Infrastructure.Climate.IPowerClient>();
            services.AddSingleton<PlanetaryPulse.Infrastructure.Climate.IPowerClient>(Power);
            services.AddHttpClient(PlanetaryPulse.Infrastructure.Impacts.AlertDispatcher.HttpClientName)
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
        if (disposing && PostgresBase is { Length: > 0 } pg)
        {
            var options = new DbContextOptionsBuilder<PulseDbContext>().UseNpgsql($"{pg};Database={_pgDatabase}").Options;
            using var db = new PulseDbContext(options);
            db.Database.EnsureDeleted();
        }

        try { File.Delete(_dbPath); } catch (IOException) { }
    }
}

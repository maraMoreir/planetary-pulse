using Microsoft.EntityFrameworkCore;
using PlanetaryPulse.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PlanetaryPulse.Infrastructure.Eonet;
using PlanetaryPulse.Infrastructure.Sync;

namespace PlanetaryPulse.Tests.Api;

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
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEonetClient>();
            services.AddSingleton<IEonetClient>(Eonet);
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

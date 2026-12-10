using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PlanetaryPulse.Infrastructure.Climate;
using PlanetaryPulse.Infrastructure.Eonet;
using PlanetaryPulse.Infrastructure.Impacts;
using PlanetaryPulse.Infrastructure.Observability;
using PlanetaryPulse.Infrastructure.Persistence;
using PlanetaryPulse.Infrastructure.Queries;
using PlanetaryPulse.Infrastructure.Sync;

namespace PlanetaryPulse.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPlanetaryPulseInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddTimeProvider();

        // Banco: SQLite para desenvolvimento/testes, PostgreSQL (com PostGIS) para produção.
        var database = DatabaseSettings.FromConfiguration(configuration);
        services.AddSingleton(database);
        if (database.Provider == DatabaseProvider.Postgres)
            services.AddDbContext<PulseDbContext>(o => o.UseNpgsql(database.ConnectionString));
        else
            services.AddDbContext<PulseDbContext, SqlitePulseDbContext>(o => o.UseSqlite(database.ConnectionString));

        // Cache: HybridCache (L1 em memória; L2 distribuído automático se houver IDistributedCache, ex.: Redis).
        services.AddHybridCache(o =>
        {
            // O endpoint do mapa devolve milhares de eventos de uma vez (alguns MB); o padrão é 1 MB.
            o.MaximumPayloadBytes = 32 * 1024 * 1024;
        });

        services.AddOptions<SyncOptions>().Bind(configuration.GetSection(SyncOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<EonetOptions>().Bind(configuration.GetSection(EonetOptions.Section)).ValidateDataAnnotations().ValidateOnStart();

        // Cliente EONET com pipeline de resiliência padrão: rate limiter, timeout total, retry com backoff
        // exponencial + jitter, circuit breaker e timeout por tentativa.
        services.AddHttpClient<IEonetClient, EonetClient>((sp, http) =>
            {
                var options = sp.GetRequiredService<IOptions<EonetOptions>>().Value;
                http.BaseAddress = new Uri(options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/");
                http.DefaultRequestHeaders.UserAgent.ParseAdd("PlanetaryPulse/1.0");
                http.Timeout = Timeout.InfiniteTimeSpan; // quem controla é o pipeline de resiliência
            })
            .AddStandardResilienceHandler()
            .Configure((HttpStandardResilienceOptions o, IServiceProvider sp) =>
            {
                var eonet = sp.GetRequiredService<IOptions<EonetOptions>>().Value;
                o.AttemptTimeout.Timeout = eonet.AttemptTimeout;
                o.TotalRequestTimeout.Timeout = eonet.TotalTimeout;
                o.CircuitBreaker.SamplingDuration = eonet.AttemptTimeout * 2;
                o.Retry.MaxRetryAttempts = 3;
            });

        // Contexto climático (NASA POWER), com o mesmo pipeline de resiliência.
        services.AddOptions<PowerOptions>().Bind(configuration.GetSection(PowerOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddHttpClient<IPowerClient, PowerClient>((sp, http) =>
            {
                http.BaseAddress = new Uri(sp.GetRequiredService<IOptions<PowerOptions>>().Value.BaseUrl.TrimEnd('/') + "/");
                http.DefaultRequestHeaders.UserAgent.ParseAdd("PlanetaryPulse/1.0");
                http.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddStandardResilienceHandler(o =>
            {
                o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(20);
                o.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(60);
                o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(60);
            });
        services.AddScoped<ClimateService>();

        // Alertas por webhook (Alerts:WebhookUrls). Cliente com retry/timeout padrão.
        services.AddOptions<AlertOptions>().Bind(configuration.GetSection(AlertOptions.Section));
        services.AddHttpClient(AlertDispatcher.HttpClientName, http => http.Timeout = Timeout.InfiniteTimeSpan)
            .AddStandardResilienceHandler();
        services.AddSingleton<AlertDispatcher>();

        services.AddSingleton<PulseMetrics>();
        services.AddSingleton<WriteGate>();
        services.AddScoped<ImpactMatcher>();
        services.AddScoped<EventSyncService>();
        services.AddScoped<EventQueries>();
        services.AddScoped<AreaService>();
        services.AddHostedService<EonetSyncWorker>();

        return services;
    }

    private static void TryAddTimeProvider(this IServiceCollection services)
    {
        if (services.All(d => d.ServiceType != typeof(TimeProvider))) services.AddSingleton(TimeProvider.System);
    }

    /// <summary>Aplica as migrations pendentes do provedor em uso (PostgreSQL com PostGIS, ou SQLite).</summary>
    public static async Task EnsurePulseDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();

        // Bancos SQLite de desenvolvimento criados antes das migrations (via EnsureCreated) não têm histórico;
        // como guardam só um espelho da EONET e áreas de teste, são recriados.
        if (db.Database.IsSqlite() && await db.Database.CanConnectAsync(ct) &&
            !(await db.Database.GetAppliedMigrationsAsync(ct)).Any() &&
            (await db.Database.GetPendingMigrationsAsync(ct)).Any() &&
            await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name = 'natural_events'").SingleAsync(ct) > 0)
        {
            scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("PlanetaryPulse.Database")
                .LogWarning("Banco SQLite de desenvolvimento sem histórico de migrations: recriando o schema.");
            await db.Database.EnsureDeletedAsync(ct);
        }

        await db.Database.MigrateAsync(ct);
    }
}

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

        var database = DatabaseSettings.FromConfiguration(configuration);
        services.AddSingleton(database);
        if (database.Provider == DatabaseProvider.Postgres)
            services.AddDbContext<PulseDbContext>(dbOptions => dbOptions.UseNpgsql(database.ConnectionString));
        else
            services.AddDbContext<PulseDbContext, SqlitePulseDbContext>(dbOptions => dbOptions.UseSqlite(database.ConnectionString));

        services.AddHybridCache(cacheOptions => cacheOptions.MaximumPayloadBytes = MaximumCachePayloadBytes);

        services.AddOptions<SyncOptions>().Bind(configuration.GetSection(SyncOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<EonetOptions>().Bind(configuration.GetSection(EonetOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<PowerOptions>().Bind(configuration.GetSection(PowerOptions.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<AlertOptions>().Bind(configuration.GetSection(AlertOptions.Section));

        services.AddHttpClient<IEonetClient, EonetClient>((serviceProvider, httpClient) =>
            {
                var eonetOptions = serviceProvider.GetRequiredService<IOptions<EonetOptions>>().Value;
                ConfigureApiClient(httpClient, eonetOptions.BaseUrl);
            })
            .AddStandardResilienceHandler()
            .Configure((HttpStandardResilienceOptions resilience, IServiceProvider serviceProvider) =>
            {
                var eonetOptions = serviceProvider.GetRequiredService<IOptions<EonetOptions>>().Value;
                resilience.AttemptTimeout.Timeout = eonetOptions.AttemptTimeout;
                resilience.TotalRequestTimeout.Timeout = eonetOptions.TotalTimeout;
                resilience.CircuitBreaker.SamplingDuration = eonetOptions.AttemptTimeout * 2;
                resilience.Retry.MaxRetryAttempts = 3;
            });

        services.AddHttpClient<IPowerClient, PowerClient>((serviceProvider, httpClient) =>
            {
                var powerOptions = serviceProvider.GetRequiredService<IOptions<PowerOptions>>().Value;
                ConfigureApiClient(httpClient, powerOptions.BaseUrl);
            })
            .AddStandardResilienceHandler(resilience =>
            {
                resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(20);
                resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(60);
                resilience.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(60);
            });

        services.AddHttpClient(AlertDispatcher.HttpClientName, httpClient => httpClient.Timeout = Timeout.InfiniteTimeSpan)
            .AddStandardResilienceHandler();

        services.AddScoped<ClimateService>();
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

    /// <summary>
    /// Aplica as migrations pendentes do provedor em uso. Um banco SQLite de desenvolvimento criado antes
    /// das migrations (sem histórico) é recriado, já que guarda só um espelho da EONET e áreas de teste.
    /// </summary>
    public static async Task EnsurePulseDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PulseDbContext>();

        if (await IsLegacySqliteDatabaseAsync(dbContext, ct))
        {
            scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
                .CreateLogger("PlanetaryPulse.Database")
                .LogWarning("Banco SQLite de desenvolvimento sem histórico de migrations: recriando o schema.");
            await dbContext.Database.EnsureDeletedAsync(ct);
        }

        await dbContext.Database.MigrateAsync(ct);
    }

    private const int MaximumCachePayloadBytes = 32 * 1024 * 1024;

    private static void ConfigureApiClient(HttpClient httpClient, string baseUrl)
    {
        httpClient.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("PlanetaryPulse/1.0");
        httpClient.Timeout = Timeout.InfiniteTimeSpan;
    }

    private static void TryAddTimeProvider(this IServiceCollection services)
    {
        if (services.All(descriptor => descriptor.ServiceType != typeof(TimeProvider)))
            services.AddSingleton(TimeProvider.System);
    }

    private static async Task<bool> IsLegacySqliteDatabaseAsync(PulseDbContext dbContext, CancellationToken ct)
    {
        var database = dbContext.Database;
        if (!database.IsSqlite() || !await database.CanConnectAsync(ct))
            return false;

        var hasAppliedMigrations = (await database.GetAppliedMigrationsAsync(ct)).Any();
        var hasPendingMigrations = (await database.GetPendingMigrationsAsync(ct)).Any();
        if (hasAppliedMigrations || !hasPendingMigrations)
            return false;

        var eventTableCount = await database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name = 'natural_events'")
            .SingleAsync(ct);
        return eventTableCount > 0;
    }
}

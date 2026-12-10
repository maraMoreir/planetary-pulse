using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PlanetaryPulse.Infrastructure;
using PlanetaryPulse.Infrastructure.Persistence;

namespace PlanetaryPulse.Tests.Infrastructure;

public class DatabaseMigrationTests
{
    [Fact]
    public async Task Banco_sqlite_antigo_sem_historico_e_recriado_com_migrations()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pulse-legacy-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={path};Pooling=False";
        try
        {
            await using (var legacy = new SqlitePulseDbContext(new DbContextOptionsBuilder<SqlitePulseDbContext>().UseSqlite(connectionString).Options))
            {
                await legacy.Database.EnsureCreatedAsync();
            }

            var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton<Microsoft.Extensions.Logging.ILoggerFactory>(NullLoggerFactory.Instance)
                .AddPlanetaryPulseInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Pulse"] = connectionString,
                    ["Sync:Enabled"] = "false",
                }).Build())
                .BuildServiceProvider();

            await services.EnsurePulseDatabaseAsync();

            await using var scope = services.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
            Assert.IsType<SqlitePulseDbContext>(dbContext);
            Assert.Empty(await dbContext.Database.GetPendingMigrationsAsync());
            Assert.Equal(0, await dbContext.MonitoredAreas.CountAsync());
        }
        finally
        {
            File.Delete(path);
        }
    }
}

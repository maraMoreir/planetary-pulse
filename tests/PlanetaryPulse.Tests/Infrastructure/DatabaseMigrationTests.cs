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
        var cs = $"Data Source={path};Pooling=False";
        try
        {
            // Simula um banco criado pela versão anterior (EnsureCreated, sem __EFMigrationsHistory).
            await using (var legacy = new SqlitePulseDbContext(new DbContextOptionsBuilder<SqlitePulseDbContext>().UseSqlite(cs).Options))
            {
                await legacy.Database.EnsureCreatedAsync();
            }

            var services = new ServiceCollection()
                .AddLogging()
                .AddSingleton<Microsoft.Extensions.Logging.ILoggerFactory>(NullLoggerFactory.Instance)
                .AddPlanetaryPulseInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Pulse"] = cs,
                    ["Sync:Enabled"] = "false",
                }).Build())
                .BuildServiceProvider();

            await services.EnsurePulseDatabaseAsync();

            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<PulseDbContext>();
            Assert.IsType<SqlitePulseDbContext>(db);
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.Equal(0, await db.MonitoredAreas.CountAsync());
        }
        finally
        {
            File.Delete(path);
        }
    }
}

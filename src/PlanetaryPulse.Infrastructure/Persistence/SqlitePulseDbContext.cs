using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PlanetaryPulse.Infrastructure.Persistence;

/// <summary>
/// Mesmo modelo do <see cref="PulseDbContext"/>, com migrations próprias para o SQLite (desenvolvimento local).
/// É a abordagem recomendada pelo EF Core para manter um conjunto de migrations por provedor.
/// </summary>
public sealed class SqlitePulseDbContext(DbContextOptions<SqlitePulseDbContext> options) : PulseDbContext(options);

internal sealed class SqliteDesignTimeDbContextFactory : IDesignTimeDbContextFactory<SqlitePulseDbContext>
{
    public SqlitePulseDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqlitePulseDbContext>().UseSqlite("Data Source=design.db").Options);
}

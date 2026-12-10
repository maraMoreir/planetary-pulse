using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PlanetaryPulse.Infrastructure.Persistence;

/// <summary>
/// Mesmo modelo do <see cref="PulseDbContext"/>, com migrations próprias para o SQLite usado em desenvolvimento.
/// </summary>
public sealed class SqlitePulseDbContext(DbContextOptions<SqlitePulseDbContext> options) : PulseDbContext(options);

internal sealed class SqliteDesignTimeDbContextFactory : IDesignTimeDbContextFactory<SqlitePulseDbContext>
{
    public SqlitePulseDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqlitePulseDbContext>().UseSqlite("Data Source=design.db").Options);
}

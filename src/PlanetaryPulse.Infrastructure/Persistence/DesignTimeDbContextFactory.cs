using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PlanetaryPulse.Infrastructure.Persistence;

/// <summary>Usado só pelo <c>dotnet ef</c> para gerar as migrations do PostgreSQL.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<PulseDbContext>
{
    public PulseDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PulseDbContext>()
            .UseNpgsql("Host=localhost;Database=planetary_pulse_design;Username=postgres;Password=postgres")
            .Options);
}

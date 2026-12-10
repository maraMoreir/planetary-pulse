using Microsoft.EntityFrameworkCore;
using PlanetaryPulse.Domain.Areas;
using PlanetaryPulse.Domain.Events;
using PlanetaryPulse.Domain.Geo;
using PlanetaryPulse.Domain.Impacts;
using PlanetaryPulse.Infrastructure.Sync;

namespace PlanetaryPulse.Infrastructure.Persistence;

public class PulseDbContext : DbContext
{
    public PulseDbContext(DbContextOptions<PulseDbContext> options) : base(options) { }

    /// <summary>Para os contextos específicos de provedor (cada um com o seu conjunto de migrations).</summary>
    protected PulseDbContext(DbContextOptions options) : base(options) { }

    public DbSet<NaturalEvent> Events => Set<NaturalEvent>();
    public DbSet<EventGeometry> EventGeometries => Set<EventGeometry>();
    public DbSet<EventUpdate> EventUpdates => Set<EventUpdate>();
    public DbSet<MonitoredArea> MonitoredAreas => Set<MonitoredArea>();
    public DbSet<AreaImpactMatch> AreaImpactMatches => Set<AreaImpactMatch>();
    public DbSet<SyncRun> SyncRuns => Set<SyncRun>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(32);
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<NaturalEvent>(e =>
        {
            e.ToTable("natural_events");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Title).HasMaxLength(500).IsRequired();
            e.Property(x => x.Link).HasMaxLength(1000);
            e.Property(x => x.Category).HasColumnName("category_code").HasMaxLength(32)
                .HasConversion<EventCategoryConverter>();
            e.Property(x => x.SourceCategoryId).HasMaxLength(64);
            e.Property(x => x.LatestMagnitudeUnit).HasMaxLength(32);
            e.Property(x => x.Sources).HasConversion(new SourcesConverter(), SourcesConverter.Comparer);
            e.Ignore(x => x.LatestPosition);
            e.Ignore(x => x.LatestGeometry);

            e.HasMany(x => x.Geometries).WithOne().HasForeignKey(g => g.EventId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.History).WithOne().HasForeignKey(h => h.EventId).OnDelete(DeleteBehavior.Cascade);
            e.Navigation(x => x.Geometries).UsePropertyAccessMode(PropertyAccessMode.Field);
            e.Navigation(x => x.History).UsePropertyAccessMode(PropertyAccessMode.Field);

            // Filtros mais usados: status + categoria + janela de datas.
            e.HasIndex(x => new { x.Status, x.Category, x.LastObservedAt });
            e.HasIndex(x => x.LastObservedAt);
            // Pré-filtro espacial (bounding box) antes do Haversine.
            e.HasIndex(x => new { x.LatestLatitude, x.LatestLongitude });
        });

        model.Entity<EventGeometry>(g =>
        {
            g.ToTable("event_geometries");
            g.HasKey(x => x.Id);
            g.Property(x => x.Shape).HasConversion(new GeoShapeConverter(), GeoShapeConverter.Comparer).IsRequired();
            g.Property(x => x.MagnitudeUnit).HasMaxLength(32);
            g.HasIndex(x => new { x.EventId, x.ObservedAt }).IsUnique();
        });

        model.Entity<EventUpdate>(h =>
        {
            h.ToTable("event_updates");
            h.HasKey(x => x.Id);
            h.Property(x => x.Description).HasMaxLength(1000);
            h.HasIndex(x => new { x.EventId, x.RecordedAt });
        });

        model.Entity<MonitoredArea>(a =>
        {
            a.ToTable("monitored_areas");
            a.HasKey(x => x.Id);
            a.Property(x => x.Name).HasMaxLength(MonitoredArea.MaxNameLength).IsRequired();
            a.Ignore(x => x.Region);
            a.HasIndex(x => x.Name);
        });

        model.Entity<AreaImpactMatch>(m =>
        {
            m.ToTable("area_impact_matches");
            m.HasKey(x => x.Id);
            m.Property(x => x.EventId).HasMaxLength(64);
            m.HasIndex(x => new { x.AreaId, x.EventId }).IsUnique();
            m.HasIndex(x => new { x.AreaId, x.IsActive, x.Severity });
            m.HasIndex(x => x.EventId);
            m.HasOne<MonitoredArea>().WithMany().HasForeignKey(x => x.AreaId).OnDelete(DeleteBehavior.Cascade);
            m.HasOne<NaturalEvent>().WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<SyncRun>(s =>
        {
            s.ToTable("sync_runs");
            s.HasKey(x => x.Id);
            s.Property(x => x.Error).HasMaxLength(2000);
            s.HasIndex(x => x.StartedAt);
        });
    }
}

/// <summary>Helpers de consulta espacial traduzíveis para SQL (pré-filtro por caixa).</summary>
public static class SpatialQueryExtensions
{
    public static IQueryable<NaturalEvent> WhereLatestPositionIn(this IQueryable<NaturalEvent> query, GeoBoundingBox box)
    {
        query = query.Where(e => e.LatestLatitude >= box.MinLatitude && e.LatestLatitude <= box.MaxLatitude);
        return box.CrossesAntimeridian
            ? query.Where(e => e.LatestLongitude >= box.MinLongitude || e.LatestLongitude <= box.MaxLongitude)
            : query.Where(e => e.LatestLongitude >= box.MinLongitude && e.LatestLongitude <= box.MaxLongitude);
    }

    /// <summary>Eventos cuja caixa da geometria mais recente intersecta a caixa dada.</summary>
    public static IQueryable<NaturalEvent> WhereExtentIntersects(this IQueryable<NaturalEvent> query, GeoBoundingBox box)
    {
        query = query.Where(e => e.MinLatitude <= box.MaxLatitude && e.MaxLatitude >= box.MinLatitude);
        return box.CrossesAntimeridian
            ? query.Where(e => e.MaxLongitude >= box.MinLongitude || e.MinLongitude <= box.MaxLongitude)
            : query.Where(e => e.MinLongitude <= box.MaxLongitude && e.MaxLongitude >= box.MinLongitude);
    }
}

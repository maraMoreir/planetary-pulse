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

    /// <summary>Usado pelos contextos específicos de provedor, cada um com o seu conjunto de migrations.</summary>
    protected PulseDbContext(DbContextOptions options) : base(options) { }

    public DbSet<NaturalEvent> Events => Set<NaturalEvent>();
    public DbSet<EventGeometry> EventGeometries => Set<EventGeometry>();
    public DbSet<EventUpdate> EventUpdates => Set<EventUpdate>();
    public DbSet<MonitoredArea> MonitoredAreas => Set<MonitoredArea>();
    public DbSet<AreaImpactMatch> AreaImpactMatches => Set<AreaImpactMatch>();
    public DbSet<SyncRun> SyncRuns => Set<SyncRun>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(32);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<NaturalEvent>(entity =>
        {
            entity.ToTable("natural_events");
            entity.HasKey(naturalEvent => naturalEvent.Id);
            entity.Property(naturalEvent => naturalEvent.Id).HasMaxLength(64);
            entity.Property(naturalEvent => naturalEvent.Title).HasMaxLength(500).IsRequired();
            entity.Property(naturalEvent => naturalEvent.Link).HasMaxLength(1000);
            entity.Property(naturalEvent => naturalEvent.Category).HasColumnName("category_code").HasMaxLength(32)
                .HasConversion<EventCategoryConverter>();
            entity.Property(naturalEvent => naturalEvent.SourceCategoryId).HasMaxLength(64);
            entity.Property(naturalEvent => naturalEvent.LatestMagnitudeUnit).HasMaxLength(32);
            entity.Property(naturalEvent => naturalEvent.Sources).HasConversion(new SourcesConverter(), SourcesConverter.Comparer);
            entity.Ignore(naturalEvent => naturalEvent.LatestPosition);
            entity.Ignore(naturalEvent => naturalEvent.LatestGeometry);

            entity.HasMany(naturalEvent => naturalEvent.Geometries)
                .WithOne()
                .HasForeignKey(geometry => geometry.EventId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(naturalEvent => naturalEvent.History)
                .WithOne()
                .HasForeignKey(update => update.EventId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(naturalEvent => naturalEvent.Geometries).UsePropertyAccessMode(PropertyAccessMode.Field);
            entity.Navigation(naturalEvent => naturalEvent.History).UsePropertyAccessMode(PropertyAccessMode.Field);

            entity.HasIndex(naturalEvent => new { naturalEvent.Status, naturalEvent.Category, naturalEvent.LastObservedAt });
            entity.HasIndex(naturalEvent => naturalEvent.LastObservedAt);
            entity.HasIndex(naturalEvent => new { naturalEvent.LatestLatitude, naturalEvent.LatestLongitude });
        });

        modelBuilder.Entity<EventGeometry>(entity =>
        {
            entity.ToTable("event_geometries");
            entity.HasKey(geometry => geometry.Id);
            entity.Property(geometry => geometry.Shape).HasConversion(new GeoShapeConverter(), GeoShapeConverter.Comparer).IsRequired();
            entity.Property(geometry => geometry.MagnitudeUnit).HasMaxLength(32);
            entity.HasIndex(geometry => new { geometry.EventId, geometry.ObservedAt }).IsUnique();
        });

        modelBuilder.Entity<EventUpdate>(entity =>
        {
            entity.ToTable("event_updates");
            entity.HasKey(update => update.Id);
            entity.Property(update => update.Description).HasMaxLength(1000);
            entity.HasIndex(update => new { update.EventId, update.RecordedAt });
        });

        modelBuilder.Entity<MonitoredArea>(entity =>
        {
            entity.ToTable("monitored_areas");
            entity.HasKey(area => area.Id);
            entity.Property(area => area.Name).HasMaxLength(MonitoredArea.MaxNameLength).IsRequired();
            entity.Ignore(area => area.Region);
            entity.HasIndex(area => area.Name);
        });

        modelBuilder.Entity<AreaImpactMatch>(entity =>
        {
            entity.ToTable("area_impact_matches");
            entity.HasKey(match => match.Id);
            entity.Property(match => match.EventId).HasMaxLength(64);
            entity.HasIndex(match => new { match.AreaId, match.EventId }).IsUnique();
            entity.HasIndex(match => new { match.AreaId, match.IsActive, match.Severity });
            entity.HasIndex(match => match.EventId);
            entity.HasOne<MonitoredArea>().WithMany().HasForeignKey(match => match.AreaId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<NaturalEvent>().WithMany().HasForeignKey(match => match.EventId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SyncRun>(entity =>
        {
            entity.ToTable("sync_runs");
            entity.HasKey(run => run.Id);
            entity.Property(run => run.Error).HasMaxLength(2000);
            entity.HasIndex(run => run.StartedAt);
        });
    }
}

public static class SpatialQueryExtensions
{
    public static IQueryable<NaturalEvent> WhereLatestPositionIn(this IQueryable<NaturalEvent> query, GeoBoundingBox box)
    {
        query = query.Where(naturalEvent => naturalEvent.LatestLatitude >= box.MinLatitude && naturalEvent.LatestLatitude <= box.MaxLatitude);
        return box.CrossesAntimeridian
            ? query.Where(naturalEvent => naturalEvent.LatestLongitude >= box.MinLongitude || naturalEvent.LatestLongitude <= box.MaxLongitude)
            : query.Where(naturalEvent => naturalEvent.LatestLongitude >= box.MinLongitude && naturalEvent.LatestLongitude <= box.MaxLongitude);
    }

    public static IQueryable<NaturalEvent> WhereExtentIntersects(this IQueryable<NaturalEvent> query, GeoBoundingBox box)
    {
        query = query.Where(naturalEvent => naturalEvent.MinLatitude <= box.MaxLatitude && naturalEvent.MaxLatitude >= box.MinLatitude);
        return box.CrossesAntimeridian
            ? query.Where(naturalEvent => naturalEvent.MaxLongitude >= box.MinLongitude || naturalEvent.MinLongitude <= box.MaxLongitude)
            : query.Where(naturalEvent => naturalEvent.MinLongitude <= box.MaxLongitude && naturalEvent.MaxLongitude >= box.MinLongitude);
    }
}

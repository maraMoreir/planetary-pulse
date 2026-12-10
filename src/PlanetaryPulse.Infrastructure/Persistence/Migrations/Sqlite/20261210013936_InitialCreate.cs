using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlanetaryPulse.Infrastructure.Persistence.Migrations.Sqlite;

/// <inheritdoc />
public partial class _20261210013936_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "monitored_areas",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Kind = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                CenterLatitude = table.Column<double>(type: "REAL", nullable: false),
                CenterLongitude = table.Column<double>(type: "REAL", nullable: false),
                RadiusKm = table.Column<double>(type: "REAL", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_monitored_areas", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "natural_events",
            columns: table => new
            {
                Id = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Title = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                Description = table.Column<string>(type: "TEXT", nullable: true),
                Link = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                category_code = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                SourceCategoryId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                ClosedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                Sources = table.Column<string>(type: "TEXT", nullable: false),
                FirstObservedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                LastObservedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                LatestLatitude = table.Column<double>(type: "REAL", nullable: false),
                LatestLongitude = table.Column<double>(type: "REAL", nullable: false),
                LatestMagnitudeValue = table.Column<double>(type: "REAL", nullable: true),
                LatestMagnitudeUnit = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                MinLatitude = table.Column<double>(type: "REAL", nullable: false),
                MinLongitude = table.Column<double>(type: "REAL", nullable: false),
                MaxLatitude = table.Column<double>(type: "REAL", nullable: false),
                MaxLongitude = table.Column<double>(type: "REAL", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_natural_events", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "sync_runs",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                StartedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                FinishedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Fetched = table.Column<int>(type: "INTEGER", nullable: false),
                Created = table.Column<int>(type: "INTEGER", nullable: false),
                Updated = table.Column<int>(type: "INTEGER", nullable: false),
                Unchanged = table.Column<int>(type: "INTEGER", nullable: false),
                Rejected = table.Column<int>(type: "INTEGER", nullable: false),
                ImpactsMatched = table.Column<int>(type: "INTEGER", nullable: false),
                ImpactsResolved = table.Column<int>(type: "INTEGER", nullable: false),
                Error = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sync_runs", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "area_impact_matches",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                AreaId = table.Column<Guid>(type: "TEXT", nullable: false),
                EventId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                DistanceKm = table.Column<double>(type: "REAL", nullable: false),
                Severity = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                FirstMatchedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                LastEvaluatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                ResolvedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_area_impact_matches", x => x.Id);
                table.ForeignKey(
                    name: "FK_area_impact_matches_monitored_areas_AreaId",
                    column: x => x.AreaId,
                    principalTable: "monitored_areas",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_area_impact_matches_natural_events_EventId",
                    column: x => x.EventId,
                    principalTable: "natural_events",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "event_geometries",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                EventId = table.Column<string>(type: "TEXT", nullable: false),
                ObservedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                Shape = table.Column<string>(type: "TEXT", nullable: false),
                MagnitudeValue = table.Column<double>(type: "REAL", nullable: true),
                MagnitudeUnit = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_event_geometries", x => x.Id);
                table.ForeignKey(
                    name: "FK_event_geometries_natural_events_EventId",
                    column: x => x.EventId,
                    principalTable: "natural_events",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "event_updates",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                EventId = table.Column<string>(type: "TEXT", nullable: false),
                RecordedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                Kind = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_event_updates", x => x.Id);
                table.ForeignKey(
                    name: "FK_event_updates_natural_events_EventId",
                    column: x => x.EventId,
                    principalTable: "natural_events",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_area_impact_matches_AreaId_EventId",
            table: "area_impact_matches",
            columns: new[] { "AreaId", "EventId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_area_impact_matches_AreaId_IsActive_Severity",
            table: "area_impact_matches",
            columns: new[] { "AreaId", "IsActive", "Severity" });

        migrationBuilder.CreateIndex(
            name: "IX_area_impact_matches_EventId",
            table: "area_impact_matches",
            column: "EventId");

        migrationBuilder.CreateIndex(
            name: "IX_event_geometries_EventId_ObservedAt",
            table: "event_geometries",
            columns: new[] { "EventId", "ObservedAt" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_event_updates_EventId_RecordedAt",
            table: "event_updates",
            columns: new[] { "EventId", "RecordedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_monitored_areas_Name",
            table: "monitored_areas",
            column: "Name");

        migrationBuilder.CreateIndex(
            name: "IX_natural_events_LastObservedAt",
            table: "natural_events",
            column: "LastObservedAt");

        migrationBuilder.CreateIndex(
            name: "IX_natural_events_LatestLatitude_LatestLongitude",
            table: "natural_events",
            columns: new[] { "LatestLatitude", "LatestLongitude" });

        migrationBuilder.CreateIndex(
            name: "IX_natural_events_Status_category_code_LastObservedAt",
            table: "natural_events",
            columns: new[] { "Status", "category_code", "LastObservedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_sync_runs_StartedAt",
            table: "sync_runs",
            column: "StartedAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "area_impact_matches");

        migrationBuilder.DropTable(
            name: "event_geometries");

        migrationBuilder.DropTable(
            name: "event_updates");

        migrationBuilder.DropTable(
            name: "sync_runs");

        migrationBuilder.DropTable(
            name: "monitored_areas");

        migrationBuilder.DropTable(
            name: "natural_events");
    }
}

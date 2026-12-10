using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlanetaryPulse.Infrastructure.Persistence.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261210013547_AreaUpdatedAt : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "UpdatedAt",
            table: "monitored_areas",
            type: "timestamp with time zone",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "UpdatedAt",
            table: "monitored_areas");
    }
}

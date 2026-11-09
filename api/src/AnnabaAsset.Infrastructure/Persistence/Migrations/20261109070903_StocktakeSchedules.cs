using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnnabaAsset.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StocktakeSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "sample_percent",
                table: "stocktakes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "schedule_id",
                table: "stocktakes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "scope_total",
                table: "stocktakes",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "stocktake_schedules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sample_percent = table.Column<int>(type: "integer", nullable: true),
                    every_months = table.Column<int>(type: "integer", nullable: false),
                    next_due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    active = table.Column<bool>(type: "boolean", nullable: false),
                    last_run_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_stocktake_id = table.Column<Guid>(type: "uuid", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stocktake_schedules", x => x.id);
                    table.ForeignKey(
                        name: "fk_stocktake_schedules_asset_categories_category_id",
                        column: x => x.category_id,
                        principalTable: "asset_categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stocktake_schedules_locations_location_id",
                        column: x => x.location_id,
                        principalTable: "locations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stocktake_schedules_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stocktake_schedules_active_next_due_date",
                table: "stocktake_schedules",
                columns: new[] { "active", "next_due_date" });

            migrationBuilder.CreateIndex(
                name: "ix_stocktake_schedules_category_id",
                table: "stocktake_schedules",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_stocktake_schedules_location_id",
                table: "stocktake_schedules",
                column: "location_id");

            migrationBuilder.CreateIndex(
                name: "ix_stocktake_schedules_tenant_id",
                table: "stocktake_schedules",
                column: "tenant_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stocktake_schedules");

            migrationBuilder.DropColumn(
                name: "sample_percent",
                table: "stocktakes");

            migrationBuilder.DropColumn(
                name: "schedule_id",
                table: "stocktakes");

            migrationBuilder.DropColumn(
                name: "scope_total",
                table: "stocktakes");
        }
    }
}

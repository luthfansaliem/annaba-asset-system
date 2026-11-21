using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnnabaAsset.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VehicleMeterAndRenewals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "every_meter",
                table: "maintenance_schedules",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "lead_meter",
                table: "maintenance_schedules",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "next_due_meter",
                table: "maintenance_schedules",
                type: "numeric(12,1)",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "meter_read_at",
                table: "assets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "meter_unit",
                table: "assets",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<decimal>(
                name: "meter_value",
                table: "assets",
                type: "numeric(12,1)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "asset_meter_readings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    value = table.Column<decimal>(type: "numeric(12,1)", nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    meter_replaced = table.Column<bool>(type: "boolean", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_meter_readings", x => x.id);
                    table.CheckConstraint("ck_meter_value", "value >= 0");
                    table.ForeignKey(
                        name: "fk_asset_meter_readings_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_meter_readings_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "asset_renewals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    number = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    expires_on = table.Column<DateOnly>(type: "date", nullable: false),
                    remind_days_before = table.Column<int>(type: "integer", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    reminded_for = table.Column<DateOnly>(type: "date", nullable: true),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    removed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_renewals", x => x.id);
                    table.CheckConstraint("ck_renewal_remind", "remind_days_before BETWEEN 0 AND 365");
                    table.ForeignKey(
                        name: "fk_asset_renewals_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_renewals_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_mnt_every_meter",
                table: "maintenance_schedules",
                sql: "every_meter IS NULL OR (every_meter > 0 AND next_due_meter IS NOT NULL AND lead_meter >= 0 AND lead_meter < every_meter)");

            migrationBuilder.CreateIndex(
                name: "ix_asset_meter_readings_asset_id_read_at",
                table: "asset_meter_readings",
                columns: new[] { "asset_id", "read_at" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_meter_readings_tenant_id",
                table: "asset_meter_readings",
                column: "tenant_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_renewals_asset_id",
                table: "asset_renewals",
                column: "asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_asset_renewals_tenant_id_expires_on",
                table: "asset_renewals",
                columns: new[] { "tenant_id", "expires_on" },
                filter: "removed_at IS NULL");

            // meter readings are a record like the asset timeline: the database refuses to change or remove them (append_only_guard comes from AssetAppendOnly)
            migrationBuilder.Sql("CREATE TRIGGER asset_meter_readings_no_update BEFORE UPDATE ON asset_meter_readings FOR EACH ROW EXECUTE FUNCTION append_only_guard();");
            migrationBuilder.Sql("CREATE TRIGGER asset_meter_readings_no_delete BEFORE DELETE ON asset_meter_readings FOR EACH ROW EXECUTE FUNCTION append_only_guard();");
            migrationBuilder.Sql("CREATE TRIGGER asset_meter_readings_no_truncate BEFORE TRUNCATE ON asset_meter_readings FOR EACH STATEMENT EXECUTE FUNCTION append_only_guard();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS asset_meter_readings_no_truncate ON asset_meter_readings;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS asset_meter_readings_no_delete ON asset_meter_readings;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS asset_meter_readings_no_update ON asset_meter_readings;");

            migrationBuilder.DropTable(
                name: "asset_meter_readings");

            migrationBuilder.DropTable(
                name: "asset_renewals");

            migrationBuilder.DropCheckConstraint(
                name: "ck_mnt_every_meter",
                table: "maintenance_schedules");

            migrationBuilder.DropColumn(
                name: "every_meter",
                table: "maintenance_schedules");

            migrationBuilder.DropColumn(
                name: "lead_meter",
                table: "maintenance_schedules");

            migrationBuilder.DropColumn(
                name: "next_due_meter",
                table: "maintenance_schedules");

            migrationBuilder.DropColumn(
                name: "meter_read_at",
                table: "assets");

            migrationBuilder.DropColumn(
                name: "meter_unit",
                table: "assets");

            migrationBuilder.DropColumn(
                name: "meter_value",
                table: "assets");
        }
    }
}

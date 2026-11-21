using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnnabaAsset.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VehicleFuelLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fuel_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    filled_on = table.Column<DateOnly>(type: "date", nullable: false),
                    litres = table.Column<decimal>(type: "numeric(8,2)", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    odometer_km = table.Column<decimal>(type: "numeric(12,1)", nullable: false),
                    station = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    receipt_attachment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fuel_entries", x => x.id);
                    table.CheckConstraint("ck_fuel_amount", "amount >= 0");
                    table.CheckConstraint("ck_fuel_km", "odometer_km >= 0");
                    table.CheckConstraint("ck_fuel_litres", "litres > 0");
                    table.ForeignKey(
                        name: "fk_fuel_entries_asset_attachments_receipt_attachment_id",
                        column: x => x.receipt_attachment_id,
                        principalTable: "asset_attachments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fuel_entries_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_fuel_entries_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_fuel_entries_asset_id_filled_on",
                table: "fuel_entries",
                columns: new[] { "asset_id", "filled_on" });

            migrationBuilder.CreateIndex(
                name: "ix_fuel_entries_receipt_attachment_id",
                table: "fuel_entries",
                column: "receipt_attachment_id");

            migrationBuilder.CreateIndex(
                name: "ix_fuel_entries_tenant_id_filled_on",
                table: "fuel_entries",
                columns: new[] { "tenant_id", "filled_on" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fuel_entries");
        }
    }
}

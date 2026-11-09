using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnnabaAsset.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DepreciationAdjustments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "depreciation_adjustments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    period = table.Column<DateOnly>(type: "date", nullable: false),
                    corrects_period = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_depreciation_adjustments", x => x.id);
                    table.ForeignKey(
                        name: "fk_depreciation_adjustments_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_depreciation_adjustments_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_adjustments_asset_id_period",
                table: "depreciation_adjustments",
                columns: new[] { "asset_id", "period" });

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_adjustments_period",
                table: "depreciation_adjustments",
                column: "period");

            migrationBuilder.CreateIndex(
                name: "ix_depreciation_adjustments_tenant_id",
                table: "depreciation_adjustments",
                column: "tenant_id");
            // a correction, once posted, can't be edited or deleted (the guard function comes from the AssetAppendOnly migration)
            migrationBuilder.Sql("CREATE TRIGGER depreciation_adjustments_no_update BEFORE UPDATE ON depreciation_adjustments FOR EACH ROW EXECUTE FUNCTION append_only_guard();");
            migrationBuilder.Sql("CREATE TRIGGER depreciation_adjustments_no_delete BEFORE DELETE ON depreciation_adjustments FOR EACH ROW EXECUTE FUNCTION append_only_guard();");
            migrationBuilder.Sql("CREATE TRIGGER depreciation_adjustments_no_truncate BEFORE TRUNCATE ON depreciation_adjustments FOR EACH STATEMENT EXECUTE FUNCTION append_only_guard();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "depreciation_adjustments");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnnabaAsset.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssetScale : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Trigram indexes make "contains" search on tag, name and serial number fast at 100k+ assets (the queries use lower(col) LIKE '%term%').
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS pg_trgm;");
            migrationBuilder.Sql("CREATE INDEX IF NOT EXISTS ix_assets_tag_trgm ON assets USING gin (lower(tag) gin_trgm_ops);");
            migrationBuilder.Sql("CREATE INDEX IF NOT EXISTS ix_assets_name_trgm ON assets USING gin (lower(name) gin_trgm_ops);");
            migrationBuilder.Sql("CREATE INDEX IF NOT EXISTS ix_assets_serial_trgm ON assets USING gin (lower(serial_no) gin_trgm_ops);");
            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_created_at1",
                table: "assets",
                columns: new[] { "tenant_id", "created_at" },
                descending: new[] { false, true },
                filter: "archived_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_name",
                table: "assets",
                columns: new[] { "tenant_id", "name" },
                filter: "archived_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_status1",
                table: "assets",
                columns: new[] { "tenant_id", "status" },
                filter: "archived_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_assets_tag_trgm;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_assets_name_trgm;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_assets_serial_trgm;");
            migrationBuilder.DropIndex(
                name: "ix_assets_tenant_id_created_at1",
                table: "assets");

            migrationBuilder.DropIndex(
                name: "ix_assets_tenant_id_name",
                table: "assets");

            migrationBuilder.DropIndex(
                name: "ix_assets_tenant_id_status1",
                table: "assets");
        }
    }
}

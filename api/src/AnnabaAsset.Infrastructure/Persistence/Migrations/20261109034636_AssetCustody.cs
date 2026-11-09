using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnnabaAsset.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssetCustody : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "holder_user_id",
                table: "assets",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "asset_assignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    holder_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    assigned_by = table.Column<Guid>(type: "uuid", nullable: true),
                    condition_out = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    note_out = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    returned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    returned_by = table.Column<Guid>(type: "uuid", nullable: true),
                    condition_in = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    note_in = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_asset_assignments", x => x.id);
                    table.ForeignKey(
                        name: "fk_asset_assignments_assets_asset_id",
                        column: x => x.asset_id,
                        principalTable: "assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_assignments_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_asset_assignments_users_holder_user_id",
                        column: x => x.holder_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_assets_holder_user_id",
                table: "assets",
                column: "holder_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_assets_tenant_id_holder_user_id",
                table: "assets",
                columns: new[] { "tenant_id", "holder_user_id" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_assignments_asset_id",
                table: "asset_assignments",
                column: "asset_id",
                unique: true,
                filter: "returned_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_asset_assignments_asset_id_assigned_at",
                table: "asset_assignments",
                columns: new[] { "asset_id", "assigned_at" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_assignments_holder_user_id_returned_at",
                table: "asset_assignments",
                columns: new[] { "holder_user_id", "returned_at" });

            migrationBuilder.CreateIndex(
                name: "ix_asset_assignments_tenant_id",
                table: "asset_assignments",
                column: "tenant_id");

            migrationBuilder.AddForeignKey(
                name: "fk_assets_users_holder_user_id",
                table: "assets",
                column: "holder_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_assets_users_holder_user_id",
                table: "assets");

            migrationBuilder.DropTable(
                name: "asset_assignments");

            migrationBuilder.DropIndex(
                name: "ix_assets_holder_user_id",
                table: "assets");

            migrationBuilder.DropIndex(
                name: "ix_assets_tenant_id_holder_user_id",
                table: "assets");

            migrationBuilder.DropColumn(
                name: "holder_user_id",
                table: "assets");
        }
    }
}

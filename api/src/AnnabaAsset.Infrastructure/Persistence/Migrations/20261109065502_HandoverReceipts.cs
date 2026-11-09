using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnnabaAsset.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HandoverReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_asset_assignments_tenant_id",
                table: "asset_assignments");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "acknowledged_at",
                table: "asset_assignments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "receipt_no",
                table: "asset_assignments",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "transferred_from_user_id",
                table: "asset_assignments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_asset_assignments_tenant_id_receipt_no",
                table: "asset_assignments",
                columns: new[] { "tenant_id", "receipt_no" },
                unique: true,
                filter: "receipt_no IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_asset_assignments_tenant_id_receipt_no",
                table: "asset_assignments");

            migrationBuilder.DropColumn(
                name: "acknowledged_at",
                table: "asset_assignments");

            migrationBuilder.DropColumn(
                name: "receipt_no",
                table: "asset_assignments");

            migrationBuilder.DropColumn(
                name: "transferred_from_user_id",
                table: "asset_assignments");

            migrationBuilder.CreateIndex(
                name: "ix_asset_assignments_tenant_id",
                table: "asset_assignments",
                column: "tenant_id");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnnabaAsset.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AssetAppendOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The asset timeline and the monthly depreciation figures are records, not working data: the database refuses to change or remove them,
            // whatever the application does (defence in depth, same idea as audit_events).
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION append_only_guard() RETURNS trigger AS $$
BEGIN
  RAISE EXCEPTION '% is append-only', TG_TABLE_NAME;
END;
$$ LANGUAGE plpgsql;");
            foreach (var t in new[] { "asset_events", "depreciation_entries" })
            {
                migrationBuilder.Sql($"CREATE TRIGGER {t}_no_update BEFORE UPDATE ON {t} FOR EACH ROW EXECUTE FUNCTION append_only_guard();");
                migrationBuilder.Sql($"CREATE TRIGGER {t}_no_delete BEFORE DELETE ON {t} FOR EACH ROW EXECUTE FUNCTION append_only_guard();");
                migrationBuilder.Sql($"CREATE TRIGGER {t}_no_truncate BEFORE TRUNCATE ON {t} FOR EACH STATEMENT EXECUTE FUNCTION append_only_guard();");
            }

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var t in new[] { "asset_events", "depreciation_entries" })
            {
                migrationBuilder.Sql($"DROP TRIGGER IF EXISTS {t}_no_truncate ON {t};");
                migrationBuilder.Sql($"DROP TRIGGER IF EXISTS {t}_no_delete ON {t};");
                migrationBuilder.Sql($"DROP TRIGGER IF EXISTS {t}_no_update ON {t};");
            }
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS append_only_guard();");

        }
    }
}

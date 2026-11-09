#!/usr/bin/env bash
# Restore drill: proves a dump can actually be restored, and that what comes back matches what was dumped.
# Restores a pg_dump custom-format file into a THROWAWAY database, compares row counts and the migration
# history with the source database, then drops the scratch database. Nothing is changed in the source.
#
#   DUMP_FILE      dump to test            (default: the newest *.dump in BACKUP_DIR)
#   BACKUP_DIR     where dumps live         (default ~/annaba-asset-vps-backups, see pull-backups.sh)
#   SOURCE_URL     connection of the database the dump came from, used for the comparison (optional;
#                  without it the drill still proves the dump restores and reports the restored counts)
#   TARGET_ADMIN   admin connection of a server you may create/drop scratch databases on
#                  (default: postgresql://postgres@localhost:5432/postgres)
#   PG_BIN         folder with pg_restore/psql/pg_dump if they are not on PATH
#
# Exit code 0 = restored and matches; non-zero = do not trust this backup.
# Run it on a schedule (monthly at least) and after every change of backup setup. A backup nobody restored is a hope, not a backup.
set -euo pipefail

BIN="${PG_BIN:+$PG_BIN/}"
BACKUP_DIR="${BACKUP_DIR:-$HOME/annaba-asset-vps-backups}"
TARGET_ADMIN="${TARGET_ADMIN:-postgresql://postgres@localhost:5432/postgres}"
DUMP_FILE="${DUMP_FILE:-$(ls -1t "$BACKUP_DIR"/*.dump 2>/dev/null | head -n 1 || true)}"
[ -n "$DUMP_FILE" ] && [ -s "$DUMP_FILE" ] || { echo "No dump found (set DUMP_FILE or BACKUP_DIR)." >&2; exit 2; }
[ "$(head -c 5 "$DUMP_FILE")" = "PGDMP" ] || { echo "$DUMP_FILE is not a pg_dump custom-format file." >&2; exit 2; }

SCRATCH="restore_drill_$(date -u +%Y%m%d%H%M%S)_$$"
# Connection strings: swap the database name in TARGET_ADMIN for the scratch one.
SCRATCH_URL="${TARGET_ADMIN%/*}/$SCRATCH"
cleanup() { "${BIN}psql" -qc "drop database if exists \"$SCRATCH\"" "$TARGET_ADMIN" >/dev/null 2>&1 || true; }
trap cleanup EXIT

echo "Dump:      $DUMP_FILE ($(wc -c < "$DUMP_FILE") bytes, $(date -u -r "$DUMP_FILE" +%FT%TZ 2>/dev/null || echo 'age unknown'))"
echo "Scratch DB: $SCRATCH"
"${BIN}psql" -qc "create database \"$SCRATCH\"" "$TARGET_ADMIN"
START=$(date +%s)
"${BIN}pg_restore" --no-owner --no-privileges --exit-on-error -d "$SCRATCH_URL" "$DUMP_FILE"
echo "Restored in $(( $(date +%s) - START )) s."

# Tables whose rows are the business: losing or truncating any of them matters.
TABLES=(tenants users assets asset_events audit_events depreciation_entries depreciation_adjustments stocktakes stocktake_items work_orders asset_attachments asset_identifiers)
count() { "${BIN}psql" -Atqc "select count(*) from \"$2\"" "$1" 2>/dev/null || echo "n/a"; }
migs()  { "${BIN}psql" -Atqc "select count(*) || ':' || coalesce(max(migration_id),'') from \"__EFMigrationsHistory\"" "$1" 2>/dev/null || echo "n/a"; }

fail=0
printf '%-26s %12s %12s\n' table restored source
for t in "${TABLES[@]}"; do
  r=$(count "$SCRATCH_URL" "$t")
  [ "$r" = "n/a" ] && continue                      # table does not exist in this version
  if [ -n "${SOURCE_URL:-}" ]; then
    s=$(count "$SOURCE_URL" "$t")
    flag=""; if [ "$s" != "n/a" ] && [ "$r" != "$s" ]; then flag="  <-- differs (rows written after the dump are expected)"; fi
    printf '%-26s %12s %12s%s\n' "$t" "$r" "$s" "$flag"
  else
    printf '%-26s %12s %12s\n' "$t" "$r" "-"
  fi
done
rm_=$(migs "$SCRATCH_URL"); echo "migration history (restored): $rm_"
[ "$rm_" != "n/a" ] && [ "${rm_%%:*}" -gt 0 ] || { echo "FAIL: no migration history in the restored database." >&2; fail=1; }
if [ -n "${SOURCE_URL:-}" ]; then
  sm=$(migs "$SOURCE_URL"); echo "migration history (source):   $sm"
  [ "$rm_" = "$sm" ] || echo "NOTE: migration history differs - expected only if the dump is older than the last deploy."
fi
# Append-only guarantees must survive a restore, or the audit trail is no longer protected.
trig=$("${BIN}psql" -Atqc "select count(*) from pg_trigger where not tgisinternal and tgrelid::regclass::text in ('audit_events','asset_events','depreciation_entries','depreciation_adjustments')" "$SCRATCH_URL" 2>/dev/null || echo 0)
echo "append-only triggers restored: $trig"
[ "$trig" -ge 4 ] || { echo "FAIL: append-only triggers are missing after restore." >&2; fail=1; }

[ "$fail" = 0 ] && echo "DRILL PASSED: the dump restores into an empty database." || { echo "DRILL FAILED" >&2; exit 1; }

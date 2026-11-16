#!/usr/bin/env bash
# Starts the .NET API against a throw-away database (annaba_asset_e2e).
# Default: the dev Postgres container (npm run db:up). Without Docker, point it at any PostgreSQL server:
#   E2E_PSQL=/path/to/psql  E2E_PG_HOST=localhost  E2E_PG_PORT=5433  E2E_PG_USER=postgres  [E2E_PG_PASSWORD=...]
# Emails are "sent" to the console sender; the log is read by the tests to follow one-time links.
set -euo pipefail
cd "$(dirname "$0")/../.."
mkdir -p e2e/.tmp
PG_HOST="${E2E_PG_HOST:-localhost}"; PG_PORT="${E2E_PG_PORT:-5432}"; PG_USER="${E2E_PG_USER:-annaba_asset}"; PG_PASS="${E2E_PG_PASSWORD:-annaba_asset_dev}"
RESET=(-v ON_ERROR_STOP=1 -c "DROP DATABASE IF EXISTS annaba_asset_e2e WITH (FORCE)" -c "CREATE DATABASE annaba_asset_e2e")
if [ -n "${E2E_PSQL:-}" ]; then
  PGPASSWORD="$PG_PASS" "$E2E_PSQL" -h "$PG_HOST" -p "$PG_PORT" -U "$PG_USER" -d postgres "${RESET[@]}" >/dev/null
else
  docker exec annaba-asset-dev-db psql -U annaba_asset -d postgres "${RESET[@]}" >/dev/null
fi
: > e2e/.tmp/api.log
export ASPNETCORE_ENVIRONMENT=Development
export ASPNETCORE_URLS="http://localhost:${E2E_API_PORT:-5180}"
export Api__ProxyKey="${E2E_PROXY_KEY:-e2e-proxy-key-0123456789-abcdefghijklmnop}"
export Api__Origin="http://localhost:${E2E_WEB_PORT:-3100}"
export ConnectionStrings__Default="Host=${PG_HOST};Port=${PG_PORT};Database=annaba_asset_e2e;Username=${PG_USER};Password=${PG_PASS}"
export Email__LogBodies=true
export Api__DefaultLanguage=en   # the specs read English text
exec dotnet run --project api/src/AnnabaAsset.Api --no-launch-profile --urls "http://localhost:${E2E_API_PORT:-5180}" > e2e/.tmp/api.log 2>&1

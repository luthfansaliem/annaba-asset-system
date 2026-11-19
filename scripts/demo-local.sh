#!/usr/bin/env bash
# One command for a local presentation: a fresh database "annaba_asset_demo" (your normal dev database is not touched), the demo accounts,
# all demo data, and the API (:5080) + UI (:3000) left running.
#
#   npm run db:up            # once: PostgreSQL in Docker
#   bash scripts/demo-local.sh            # (re)build everything from scratch, then open http://localhost:3000
#   bash scripts/demo-local.sh stop       # stop the API and UI it started
#
# Sign in as sarah.wijaya@annabadigital.io (super admin, password in api/README.md) or as any demo account below.
# The demo accounts share DEMO_USERS_PASSWORD (default for local use only: Demo-Annaba-2026!).
set -euo pipefail
cd "$(dirname "$0")/.."
TMP=.demo; mkdir -p "$TMP"
DB=annaba_asset_demo
KEY=dev-proxy-key-0123456789abcdef0123456789abcdef
export DEMO_USERS_PASSWORD="${DEMO_USERS_PASSWORD:-Demo-Annaba-2026!}"
PSQL=(docker exec -i annaba-asset-dev-db psql -v ON_ERROR_STOP=1 -U annaba_asset)

stop() { for f in "$TMP"/api.pid "$TMP"/ui.pid; do [ -f "$f" ] && kill "$(cat "$f")" 2>/dev/null || true; rm -f "$f"; done; }
if [ "${1:-}" = "stop" ]; then stop; echo "Stopped."; exit 0; fi

wait_for() { for _ in $(seq 1 120); do curl -sf "$1" >/dev/null 2>&1 && return 0; sleep 1; done; echo "Timed out waiting for $1 (see $TMP/*.log)"; exit 1; }

echo "1/6 Fresh database $DB"
stop
lsof -tiTCP:5080 -sTCP:LISTEN >/dev/null 2>&1 && { echo "Port 5080 is in use by another process. Stop it first."; exit 1; }
"${PSQL[@]}" -d postgres -c "DROP DATABASE IF EXISTS $DB WITH (FORCE)" -c "CREATE DATABASE $DB" >/dev/null

export ASPNETCORE_ENVIRONMENT=Development
export ConnectionStrings__Default="Host=localhost;Port=5432;Database=$DB;Username=annaba_asset;Password=annaba_asset_dev"
export Api__ProxyKey=$KEY
echo "2/6 Build and migrate (adds the 4 development accounts)"
dotnet build api/src/AnnabaAsset.Api -v q -nologo >/dev/null
dotnet run --project api/src/AnnabaAsset.Api --no-launch-profile --no-build -- --migrate >"$TMP/migrate.log" 2>&1
echo "3/6 Demo accounts"
dotnet run --project api/src/AnnabaAsset.Api --no-launch-profile --no-build -- --seed-demo-users | sed 's/^/    /'

echo "4/6 Start API (:5080) and UI (:3000)"
nohup dotnet run --project api/src/AnnabaAsset.Api --no-launch-profile --no-build >"$TMP/api.log" 2>&1 & echo $! >"$TMP/api.pid"
wait_for http://localhost:5080/health
if curl -sf http://localhost:3000/login >/dev/null 2>&1; then echo "    UI already running on :3000 (it must point at http://localhost:5080)"; else
  API_URL=http://localhost:5080 API_PROXY_KEY=$KEY nohup npm run dev -- -p 3000 >"$TMP/ui.log" 2>&1 & echo $! >"$TMP/ui.pid"
  wait_for http://localhost:3000/login
fi

echo "5/6 Demo data (about 2 minutes)"
DEMO_BASE_URL=http://localhost:3000 DEMO_EMAIL=sarah.wijaya@annabadigital.io DEMO_PASSWORD='Passw0rd!demo' node scripts/seed-demo.mjs

echo "6/6 Spread dates over the year, reset the sign-in counters the seeding used up"
"${PSQL[@]}" -d $DB -q -f - <scripts/demo-backdate.sql
"${PSQL[@]}" -d $DB -qc "DELETE FROM rate_limit_buckets WHERE key LIKE 'login:%'"

cat <<EOF

Ready: http://localhost:3000
  Super admin      sarah.wijaya@annabadigital.io        (password: api/README.md)
  Asset manager    andi.saputra@demo.annabadigital.io
  Custodian        siti.rahmawati@demo.annabadigital.io
  Technician       bambang.hidayat@demo.annabadigital.io
  Finance          dewi.anggraini@demo.annabadigital.io
  User admin       hendra.kurniawan@demo.annabadigital.io
  Auditor          ratna.wulandari@demo.annabadigital.io
  Employee         fajar.ramadhan@demo.annabadigital.io  (receipt not confirmed, damage report waiting)
  Demo accounts' password: \$DEMO_USERS_PASSWORD. Stop with: bash scripts/demo-local.sh stop
EOF

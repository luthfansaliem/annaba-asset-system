# Annaba Asset – Enterprise Asset Management

Asset management for organisations that need one trustworthy register: a Next.js 15 web app (repo root) in front of a .NET 10 API (`api/`) with PostgreSQL, built on the Annaba Identity & Access foundation (sign-in with MFA and SSO, users, roles, tenants, audit log, English and Bahasa Indonesia, light and dark theme).

What it does:
- **Register** – categories with custom fields, locations, cost centers, assets with automatic tags, QR labels, CSV import/export, summary.
- **Custody** – hand-out and return, lifecycle statuses, "My Assets", requests and damage/loss reports with approval, offboarding guard.
- **Physical counts** – freeze, scan (USB scanner, typing or camera), differences, reconcile, close, export.
- **Maintenance** – work orders, checklists, costs, preventive schedules by date or by km/hours (whichever comes first) that raise work orders on time.
- **Stock** – consumables counted by quantity (ATK, APD, mess supplies): per-location balances, receive / hand out to a person or cost center / move / count correction, moving-average cost, low-stock alerts, usage reports.
- **Vehicles** – odometer/hour-meter readings (the holder can log them), documents with an end date (STNK, vehicle tax, KIR, insurance, permits) with reminders and a renewals list.
- **Fuel (BBM)** – per-vehicle fuel log (the holder logs fills from My Assets), km per litre, receipt photos, costs hidden without `assets.view_cost`, a fill today moves the odometer (so km services fall due), and a fuel report with CSV. Pool vehicle booking lives in the GA helpdesk app.
- **Finance** – depreciation policy, monthly run, closed periods, disposals with a second approver. Exports figures; posts nothing.
- **Reports** – six standard reports with CSV export; email notifications.

Start with `docs/asset-management/README.md` (product requirements, design, environment, operations runbook and the current progress report).

## Quick start

```bash
npm ci
npm run db:up                                   # PostgreSQL 16 in Docker (localhost:5432)
export Api__ProxyKey=dev-proxy-key-0123456789abcdef0123456789abcdef
npm run api:run                                 # API on http://localhost:5080 (migrates and seeds in Development)
API_URL=http://localhost:5080 API_PROXY_KEY=$Api__ProxyKey npm run dev   # UI on http://localhost:3000
```

Demo users (Development only) are listed in `api/README.md`.

## Checks

```bash
npm run typecheck && npm run lint && npm test      # UI: types, lint, vitest
npm run api:test                                    # API: needs Docker (Testcontainers starts PostgreSQL)
npm run build && npm run test:e2e                   # end-to-end (Playwright, needs the dev database container)
```

## Structure
- `src/app` – routes (App Router); `src/middleware.ts` – API proxy and the script CSP
- `src/components` – `ui` primitives, `data` (tables, dialogs), `charts`, `iam` (user/role/invitation screens), `assets` (register, custody, count, maintenance, finance), `auth`
- `src/i18n` – `t("English text")` and the Bahasa Indonesia dictionary (`id.ts`)
- `src/config/nav.ts` – sidebar driven by permissions
- `api/` – .NET solution: `Domain`, `Application`, `Infrastructure`, `Api`, `Tests` (see `api/README.md`)
- `deploy/` – Coolify/Docker Compose deployment, env example, backup pull script
- `docs/asset-management/` – the asset product: PRD, design per phase, environment, operations runbook, progress report. `docs/01…22` are the identity template's own history (ops notes in `docs/22-staging-runbook.md`)
- `e2e/` – Playwright specs

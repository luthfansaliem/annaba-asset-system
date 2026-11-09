# Annaba Asset – Identity & Access

Identity and access management starter kit: a Next.js 15 web app (repo root) in front of a .NET 10 API (`api/`) with PostgreSQL.
Sign-in with MFA and SSO (OIDC), users, roles and permissions, invitations, access requests and reviews, audit log, per-tenant settings and security policy, support mode for the platform operator, account closure and data export, English and Bahasa Indonesia, light and dark theme.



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
- `src/components` – `ui` primitives, `data` (tables, dialogs), `charts`, `iam` (user/role/invitation screens), `auth`
- `src/i18n` – `t("English text")` and the Bahasa Indonesia dictionary (`id.ts`)
- `src/config/nav.ts` – sidebar driven by permissions
- `api/` – .NET solution: `Domain`, `Application`, `Infrastructure`, `Api`, `Tests` (see `api/README.md`)
- `deploy/` – Coolify/Docker Compose deployment, env example, backup pull script
- `docs/` – product, architecture, security and operations documents (start at `docs/01-prd.md`; ops in `docs/22-staging-runbook.md`)
- `e2e/` – Playwright specs

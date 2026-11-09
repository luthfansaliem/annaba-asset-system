# Asset Management — Lingkungan pengembangan

Cara menyiapkan mesin dev (dibuat di Windows 11) dan status verifikasi terakhir.

## Yang dibutuhkan
| Alat | Versi | Catatan |
|---|---|---|
| Node.js | **≥ 20.19** (dipakai 22 LTS) | Node 20.16 gagal menjalankan vitest (`ERR_REQUIRE_ESM`) |
| .NET SDK | 10.0 | Pada mesin ini dipasang di `~/.dotnet` lewat `dotnet-install.ps1` (tanpa admin) |
| PostgreSQL | 16 | Pada mesin ini: binari portabel di `~/.pg16`, data di `~/.pg16/data`, port **5433**, user `postgres` tanpa password (hanya localhost, hanya dev) |
| Docker | opsional | Hanya untuk `npm run db:up` dan Testcontainers |
| Playwright Chromium | `npx playwright install chromium` | Untuk tes e2e |

## Menjalankan PostgreSQL portabel
```bash
~/.pg16/pgsql/bin/pg_ctl.exe -D ~/.pg16/data -o "-p 5433" -l ~/.pg16/pg.log start
~/.pg16/pgsql/bin/pg_ctl.exe -D ~/.pg16/data stop
```

## Pemeriksaan
```bash
npm ci
npm run typecheck && npm run lint && npm test            # UI
cd api && dotnet build AnnabaAsset.sln                    # API
```

### Tes backend tanpa Docker
Set `TEST_PG_ADMIN` ke server PostgreSQL dengan hak `CREATE DATABASE`; tiap kelas tes membuat database sendiri. Tanpa variabel itu, tes memakai Testcontainers (butuh Docker) seperti template aslinya.
```bash
export TEST_PG_ADMIN="Host=localhost;Port=5433;Username=postgres;Include Error Detail=true;Maximum Pool Size=100"
cd api && dotnet test AnnabaAsset.sln
```

### Tes e2e (Playwright) tanpa Docker
```bash
npm run build
export E2E_PSQL=~/.pg16/pgsql/bin/psql.exe E2E_PG_HOST=localhost E2E_PG_PORT=5433 E2E_PG_USER=postgres
npx playwright test                      # semua
npx playwright test e2e/assets.spec.ts   # hanya modul asset
```
`e2e/scripts/start-api.sh` mereset database `annaba_asset_e2e` tiap kali dijalankan.

### Menjalankan aplikasi
```bash
export Api__ProxyKey=dev-proxy-key-0123456789abcdef0123456789abcdef
export ConnectionStrings__Default="Host=localhost;Port=5433;Database=annaba_asset;Username=postgres"
npm run api:run                                                                         # http://localhost:5080 (migrasi + seed otomatis di Development)
API_URL=http://localhost:5080 API_PROXY_KEY=$Api__ProxyKey npm run dev                  # http://localhost:3000
```
Pengguna demo (Development) tercantum di `api/README.md`; `sarah.wijaya@annabadigital.io` (super admin) memiliki semua izin asset. Role `asset_manager` dan `asset_custodian` ikut di-seed; tetapkan lewat Users → detail → Roles.

## Status verifikasi terakhir (2026-11-09)
| Pemeriksaan | Hasil |
|---|---|
| `npm run typecheck`, `npm run lint`, `npm test` (36 tes) | Hijau |
| `npm run build` (produksi) | Hijau |
| `dotnet build` | Hijau |
| Tes backend penuh (template + asset) | 350 lulus, 0 gagal (sebelum slice 1.5/1.6); `AssetRegisterTests` 14 lulus sesudahnya |
| Playwright `assets.spec.ts` | 5 lulus |

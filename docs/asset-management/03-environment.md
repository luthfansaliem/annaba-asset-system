# Asset Management — Lingkungan pengembangan

Status mesin yang dipakai membangun Fase 0–1 (Windows 11) dan cara menjalankannya.

## Yang dibutuhkan
| Alat | Versi | Catatan |
|---|---|---|
| Node.js | **≥ 20.19** (dipakai 22 LTS) | Node 20.16 gagal menjalankan vitest (`ERR_REQUIRE_ESM`) |
| .NET SDK | 10.0 | Dipasang di `~/.dotnet` tanpa admin lewat `dotnet-install.ps1` |
| PostgreSQL | 16 | Untuk API dan tes backend |
| Docker | opsional | Hanya bila ingin `npm run db:up` dan Testcontainers |

## Menjalankan
```bash
npm ci
npm run typecheck && npm run lint && npm test          # UI
cd api && dotnet build AnnabaAsset.sln                  # API
```

### Tes backend tanpa Docker
Fixture tes bisa memakai server PostgreSQL biasa. Set `TEST_PG_ADMIN` ke connection string dengan hak `CREATE DATABASE`; tiap kelas tes membuat database sendiri.
```bash
export TEST_PG_ADMIN="Host=localhost;Port=5432;Username=postgres;Password=...;Include Error Detail=true"
cd api && dotnet test AnnabaAsset.sln
```
Tanpa variabel itu, tes tetap memakai Testcontainers (butuh Docker) seperti template aslinya.

### Menjalankan aplikasi
```bash
export Api__ProxyKey=dev-proxy-key-0123456789abcdef0123456789abcdef
export ConnectionStrings__Default="Host=localhost;Port=5432;Database=annaba_asset;Username=postgres;Password=..."
npm run api:run                                                                         # http://localhost:5080 (migrasi + seed otomatis di Development)
API_URL=http://localhost:5080 API_PROXY_KEY=$Api__ProxyKey npm run dev                  # http://localhost:3000
```
Pengguna demo (Development) tercantum di `api/README.md`. Role `asset_manager` dan `asset_custodian` ikut di-seed; tetapkan lewat Users → detail → Roles.

## Status verifikasi
| Pemeriksaan | Hasil |
|---|---|
| `npm run typecheck`, `npm run lint`, `npm test` (36 tes) | Hijau |
| `npm run build` (produksi) | Hijau, semua rute asset terkompilasi |
| `dotnet build` | Hijau |
| Tes backend yang tidak butuh database (54 tes) | Hijau |
| Tes backend dengan database (termasuk `AssetRegisterTests`) | **Belum dijalankan**: mesin ini belum punya Docker maupun PostgreSQL yang boleh dijalankan; lihat laporan slice |
| Playwright e2e | Belum dijalankan (butuh API + database) |

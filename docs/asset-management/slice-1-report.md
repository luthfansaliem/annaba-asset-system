# Laporan Fase 1: slice 1.1, 1.2, 1.4, 1.5, 1.6

Tanggal: 2026-11-09 · Branch: `feature/asset-management`

## Yang sudah ada
| Slice | Isi | Kebutuhan PRD | Status |
|---|---|---|---|
| 0.x | Keputusan AD-01…12, rebrand ke "Annaba Asset" (`init-project`), desain Fase 1, kerangka modul, permission & role baru | Fase 0 | Selesai |
| 1.1 | Master data: kategori (pohon + kolom kustom), lokasi (pohon), cost center. API, UI, arsip/pulihkan, audit | MST-001…003 | **Selesai & terverifikasi** |
| 1.2 | Asset: buat, daftar server-side (cari/filter/sortir/paginasi), detail, edit dengan kontrol versi, arsip/pulihkan, tag otomatis atomik, timeline, audit, nilai disembunyikan tanpa `assets.view_cost` | AST-001…004, 008, 012, 013 | **Selesai & terverifikasi** |
| 1.4 | Label QR: halaman cetak (`/assets/labels`), tombol cetak di daftar dan detail, URL stabil `/a/{tag}` | AST-010 | **Selesai & terverifikasi** |
| 1.5 | Impor CSV (cek dulu, lalu impor; per baris; maks 500), ekspor CSV (ikut filter, kolom biaya hanya bagi yang berhak, sel formula dinetralkan) | AST-009 | **Selesai & terverifikasi** |
| 1.6 | Ringkasan di halaman register: total, garansi segera berakhir/habis, tanpa lokasi, donut status, kategori teratas, total biaya (bila berhak) | RPT-001 | **Selesai & terverifikasi** |

## Belum dikerjakan di Fase 1
- 1.3 lampiran foto/dokumen (AST-006)
- 1.7 vendor, model, hierarki asset (MST-004/005, AST-005); bulk create dan duplikasi (AST-007)

## Berkas utama
- Backend: `api/src/AnnabaAsset.Domain/Entities/Assets.cs`, `Application/Assets/` (`AssetService`, `AssetMasterService`, `AssetImportService`), `Api/Endpoints/AssetEndpoints.cs`, migrasi `*_AssetRegister.cs`
- Permission/role: `Domain/Security/Permissions.cs` (9 permission asset; role `asset_manager`, `asset_custodian`)
- Frontend: `src/app/(app)/assets/**`, `src/app/(app)/a/[tag]`, `src/components/assets/**`, menu di `src/config/nav.ts`, terjemahan `src/i18n/id-assets.ts`
- Tes: `api/tests/AnnabaAsset.Tests/AssetRegisterTests.cs` (14 tes), `e2e/assets.spec.ts` (5 tes)

## Bukti (dijalankan 2026-11-09 pada PostgreSQL 16.6 lokal)
| Pemeriksaan | Hasil |
|---|---|
| UI: typecheck, lint, 36 tes vitest, `next build` | Hijau |
| API: `dotnet build` | Hijau (0 error) |
| Seluruh tes backend (template + asset), sebelum slice 1.5/1.6 | **350 lulus, 0 gagal** |
| `AssetRegisterTests` setelah slice 1.5/1.6 | **14 lulus, 0 gagal** |
| Playwright `assets.spec.ts` | **5 lulus**: alur master data → asset → label QR → arsip/pulihkan, impor CSV, ekspor, axe (WCAG 2.1 A/AA serious/critical) pada 4 halaman, akses ditolak untuk user biasa |

Masalah yang ditemukan dan diperbaiki lewat tes: query ringkasan (`GroupBy` ke tipe record) menghasilkan error 500; diganti ke hasil anonim yang dibentuk di memori.

## Catatan teknis / keputusan
- Tag: `UPDATE … SET last = last + 1` pada `asset_tag_counters` mengunci baris sampai transaksi selesai; dibuktikan oleh tes 12 pembuatan paralel tanpa tag ganda.
- `assets.version` adalah concurrency token EF; edit dengan versi lama → 409.
- Pencarian memakai `lower(...) LIKE` (wildcard di-escape oleh EF). Index trigram ditunda ke Fase 7 (butuh ekstensi `pg_trgm`).
- `asset_events` bersifat append-only di level aplikasi; trigger DB seperti `audit_events` ditunda (dicatat untuk hardening).
- Impor memakai `AssetService.CreateAsync` per baris, jadi aturannya identik dengan buat tunggal; dry-run memakai `PreviewAsync`.
- Tes lama `TenantTests` diperbarui karena tenant baru kini memiliki 6 role sistem, bukan 4.
- Fixture tes backend dan `e2e/scripts/start-api.sh` kini bisa memakai PostgreSQL tanpa Docker (lihat `03-environment.md`).

# Laporan Fase 1: slice 1.1, 1.2, 1.4 (dan sebagian 1.3/1.5/1.6)

Tanggal: 2026-11-09 · Branch: `feature/asset-management`

## Yang sudah ada
| Slice | Isi | Kebutuhan PRD | Status |
|---|---|---|---|
| 0.x | Keputusan AD-01…12, rebrand ke "Annaba Asset" (`init-project`), desain Fase 1, kerangka modul, permission & role baru | Fase 0 | Selesai |
| 1.1 | Master data: kategori (pohon + kolom kustom), lokasi (pohon), cost center. API, UI, arsip/pulihkan, audit | MST-001…003 | Selesai (kode + build) |
| 1.2 | Asset: buat, daftar server-side (cari/filter/sortir/paginasi), detail, edit dengan kontrol versi, arsip/pulihkan, tag otomatis atomik, timeline, audit, nilai disembunyikan tanpa `assets.view_cost` | AST-001…004, 008, 012, 013 | Selesai (kode + build) |
| 1.4 | Label QR: halaman cetak (`/assets/labels`), tombol cetak di daftar dan detail, URL stabil `/a/{tag}` | AST-010 | Selesai (kode + build) |

## Belum dikerjakan di Fase 1
- 1.3 lampiran foto/dokumen (AST-006)
- 1.5 impor/ekspor CSV, bulk create, duplikasi (AST-007, 009)
- 1.6 dashboard asset (RPT-001)
- 1.7 vendor, model, hierarki asset (MST-004/005, AST-005)

## Berkas utama
- Backend: `api/src/AnnabaAsset.Domain/Entities/Assets.cs`, `Application/Assets/AssetService.cs`, `AssetMasterService.cs`, `Api/Endpoints/AssetEndpoints.cs`, migrasi `*_AssetRegister.cs`
- Permission/role: `Domain/Security/Permissions.cs` (7 permission, role `asset_manager`, `asset_custodian`)
- Frontend: `src/app/(app)/assets/**`, `src/app/(app)/a/[tag]`, `src/components/assets/**`, menu di `src/config/nav.ts`, terjemahan `src/i18n/id-assets.ts`
- Tes: `api/tests/AnnabaAsset.Tests/AssetRegisterTests.cs` (otorisasi, nilai tersembunyi, tag paralel, versi usang, custom field, validasi, arsip, pencarian, aturan master data, isolasi tenant)

## Bukti
| Pemeriksaan | Hasil |
|---|---|
| UI: typecheck, lint, 36 tes vitest, `next build` | Hijau |
| API: `dotnet build` | Hijau (0 error) |
| Tes backend tanpa database (54) | Hijau |
| `AssetRegisterTests` (12 tes) dan seluruh tes backend lain | **Belum dijalankan.** Tes ditulis dan terkompilasi, tetapi butuh PostgreSQL. Eksekusi PostgreSQL portabel hasil unduhan diblokir oleh pengaman sesi ini, dan Docker tidak terpasang |
| Playwright e2e untuk alur asset | Belum ditulis/dijalankan |

**Konsekuensi:** perilaku di sisi database (tag paralel, partial unique index, query filter tenant, migrasi dari nol) belum terbukti dengan eksekusi. Jangan tandai slice 1.1/1.2 "selesai" sebelum langkah di bawah dijalankan.

## Langkah verifikasi (jalankan di mesin dengan PostgreSQL atau Docker)
1. `cd api && dotnet test AnnabaAsset.sln` (lihat `03-environment.md` untuk `TEST_PG_ADMIN`). Harapan: semua hijau, termasuk `AssetRegisterTests`.
2. Perbaiki bila ada yang gagal. Tebakan terdekat bila ada kegagalan: urutan pengurutan nama di collation, atau pengaturan tenant lain pada tes isolasi.
3. Jalankan API + UI, masuk sebagai `asset_manager`, lalu cek manual: tambah kategori → lokasi → asset → cetak label → arsip/pulihkan.

## Catatan teknis / keputusan
- Tag: `UPDATE … SET last = last + 1` pada `asset_tag_counters` mengunci baris sampai transaksi selesai, jadi dua pembuatan paralel tidak bisa menerima nomor sama.
- `assets.version` adalah concurrency token EF; edit dengan versi lama → 409.
- Pencarian memakai `lower(...) LIKE` (wildcard di-escape oleh EF). Index trigram ditunda ke Fase 7 (butuh ekstensi `pg_trgm`).
- `asset_events` bersifat append-only di level aplikasi; trigger DB seperti `audit_events` ditunda (dicatat untuk hardening).
- Tes lama `TenantTests` diperbarui karena tenant baru kini memiliki 6 role sistem, bukan 4.

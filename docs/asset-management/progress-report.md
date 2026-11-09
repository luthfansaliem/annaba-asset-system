# Laporan kemajuan — Annaba Asset

Tanggal: 2026-11-09 · Branch: `feature/asset-management` (belum di-push) · Basis: template Annaba Identity & Access

## Ringkasan
Fase 0–3 selesai dan terverifikasi: pondasi, Asset Register, serah terima & permintaan, dan verifikasi fisik (stocktake). Fitur yang belum ada ditandai di bawah.

## Bukti (dijalankan pada PostgreSQL 16.6 lokal, 2026-11-09)
| Pemeriksaan | Hasil |
|---|---|
| `npm run typecheck`, `npm run lint`, `npm test` | Hijau (36 tes unit UI; 0 error lint) |
| `npm run build` | Hijau |
| `dotnet build` | Hijau, 0 error |
| Tes backend penuh (xUnit, PostgreSQL asli) | **372 lulus, 0 gagal** (di dalamnya 33 tes modul asset) |
| Playwright penuh | **110 lulus, 0 gagal** (di dalamnya 12 tes modul asset, axe WCAG A/AA, responsif 375–1440 px) |

## Yang bisa dilakukan sekarang (per peran)
| Peran | Kemampuan |
|---|---|
| Asset Manager | Kelola kategori (kolom kustom), lokasi, cost center; daftar/tambah/ubah/arsip asset; impor & ekspor CSV; cetak label QR; serah-terima; ubah status; setujui permintaan; mulai, rekonsiliasi, dan tutup stocktake; lihat biaya |
| Asset Custodian | Daftarkan dan ubah asset; impor; serah-terima; setujui permintaan; hitung (scan) di stocktake. Tidak melihat biaya, tidak mengarsipkan |
| Karyawan | Lihat aset yang dipegang (Aset Saya, tanpa biaya); ajukan permintaan perlengkapan; laporkan rusak/hilang |
| Auditor | Baca register, biaya, dan hasil stocktake |

## Modul dan berkas
- **Backend** `api/src/AnnabaAsset.*`: `Domain/Entities/Assets.cs`; `Application/Assets/` (`AssetMasterService`, `AssetService`, `AssetImportService`, `AssetCustodyService`, `AssetRequestService`, `StocktakeService`); `Api/Endpoints/AssetEndpoints.cs`; 5 migrasi EF (`AssetRegister`, `AssetCustody`, `AssetRequests`, `Stocktake`, + migrasi template).
- **Frontend**: `src/app/(app)/assets/**`, `my-assets`, `asset-requests`, `a/[tag]`; `src/components/assets/**`; terjemahan `src/i18n/id-assets.ts`.
- **Tes**: `AssetRegisterTests` (14), `AssetCustodyTests` (9), `AssetRequestTests` (5), `StocktakeTests` (5); e2e `assets`, `custody`, `requests`, `stocktake`.

## Keamanan dan kualitas yang sudah dibuktikan tes
Isolasi antar organisasi pada setiap modul (tenant lain mendapat 404/kosong); izin per endpoint (deny by default); nilai/biaya tidak dikirim tanpa `assets.view_cost` (termasuk ekspor, ringkasan, dan audit); satu pemegang aktif dan satu hitungan terbuka dijamin database; 12 pembuatan asset paralel tanpa tag ganda; 5 check-out paralel menghasilkan tepat satu pemegang; kontrol versi (409 untuk data usang); netralisasi formula pada ekspor CSV; pemilik tidak bisa memutuskan permintaannya sendiri.

## Belum dikerjakan
| Item | Catatan |
|---|---|
| 1.3 Lampiran foto/dokumen (AST-006) | Perlu adapter penyimpanan file |
| 1.7 Vendor, model, hierarki asset, bulk create/duplikasi | |
| CUS-003/005 Transfer + berita acara serah terima | |
| CUS-006 Notifikasi email, CUS-007 offboarding | Outbox email template sudah ada, tinggal dipakai |
| STK-006 Jadwal/sampling, stocktake offline | Offline butuh tinjauan keamanan (service worker) |
| Fase 4 Maintenance, Fase 5 Finance, Fase 6 Laporan & API key, Fase 7 Hardening | Sesuai PRD |
| Pemindaian kamera | Kode ada (`BarcodeDetector`); belum diuji di perangkat nyata |
| Playwright pada Docker/CI | Skrip e2e kini bisa tanpa Docker; workflow CI template belum disesuaikan |
| Konfigurasi produksi | Nama domain/host staging hasil rename masih nilai bawaan skrip (`staging.annabadigital.io`, `deploy@your-vps-host`) — ganti sebelum deploy |

## Catatan lingkungan
Node 22, .NET 10, dan PostgreSQL portabel dipasang di folder pengguna (`~/.node22`, `~/.dotnet`, `~/.pg16`); detail dan perintahnya di `03-environment.md`. Server PostgreSQL lokal (port 5433) sengaja `trust` tanpa password, hanya untuk dev di localhost. Belum ada yang di-push ke GitHub.

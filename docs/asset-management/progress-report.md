# Laporan kemajuan — Annaba Asset

Tanggal: 2026-11-09 · Branch: `feature/asset-management` (belum di-push) · Basis: template Annaba Identity & Access

## Kesimpulan jujur
Fase 0–6 selesai dan terverifikasi (kecuali API key, yang sengaja ditunda karena belum ada sistem tujuan). Fase 7 (hardening) sebagian: indeks performa, penjaga data tak-berubah di database, runbook. **Siap untuk staging dan UAT, belum saya sebut production ready**: ada fitur yang belum ada dan beberapa hal belum pernah dicoba di lingkungan nyata (lihat "Belum").

## Bukti (dijalankan pada PostgreSQL 16.6 lokal, 2026-11-09)
| Pemeriksaan | Hasil |
|---|---|
| `npm run typecheck`, `npm run lint`, `npm test` | Hijau (36 tes unit UI; 0 error lint) |
| `npm run build` | Hijau |
| `dotnet build` | Hijau |
| Tes backend penuh (xUnit, PostgreSQL asli) | **398 lulus, 0 gagal** (di dalamnya 14 tes register, 9 custody, 5 request, 5 stocktake, 6 maintenance, 11 finance+penyusutan, 3 laporan, 3 notifikasi, 2 offboarding/append-only, 1 beban) |
| Playwright spesifikasi template | 100 lulus (2 tes template yang goyah diperbaiki: tombol kirim menunggu daftar role; menunggu toast sebelum membuka menu baris terakhir) |
| Playwright spesifikasi asset | 17 lulus (register, custody, request, stocktake, maintenance, keuangan, laporan; termasuk axe WCAG A/AA pada halaman register) |
| Beban 100.000 asset (satu organisasi) | daftar 41–58 ms, pencarian teks 167 ms, ringkasan 297 ms (median, setelah `ANALYZE`); angka lengkap di `08-operations.md` |

## Yang sudah jadi
| Fase | Isi | Status |
|---|---|---|
| 0 | Keputusan, rebrand, desain, kerangka | Selesai |
| 1 | Master data, register, tag otomatis, label QR, impor/ekspor CSV, ringkasan | Selesai (sisa: lampiran, vendor/model/hierarki/bulk create) |
| 2 | Lifecycle, check-out/in, Aset Saya, permintaan, laporan rusak/hilang, approval, fulfilment, email, offboarding | Selesai (sisa: transfer + berita acara) |
| 3 | Stocktake: bekukan, scan (USB/ketik/kamera), selisih, rekonsiliasi, tutup, ekspor | Selesai (sisa: jadwal/sampling, offline) |
| 4 | Work order, checklist, biaya, jadwal preventif + worker, KPI | Selesai |
| 5 | Kebijakan penyusutan, run bulanan idempoten, tutup periode, disposal dengan approver kedua, ekspor | Selesai (sisa: entri penyesuaian, penyusutan fiskal) |
| 6 | 6 laporan standar + ekspor CSV berizin | Selesai (API key/webhook ditunda) |
| 7 | Indeks trigram dan parsial, trigger append-only, runbook operasi, README | Sebagian |

## Keamanan dan kualitas yang dibuktikan tes
Isolasi antar organisasi di setiap modul; izin per endpoint (deny by default); biaya/nilai tidak dikirim tanpa izin (daftar, ekspor, ringkasan, laporan, audit, email); satu pemegang aktif, satu hitungan terbuka, satu entri penyusutan per bulan dijamin database; tag tidak pernah ganda di bawah beban paralel; kontrol versi (409); netralisasi formula pada CSV; pemohon tidak bisa memutuskan permintaannya sendiri (akses, aset, pelepasan); periode keuangan tertutup tidak bisa ditulis; `audit_events`, `asset_events`, `depreciation_entries` ditolak diubah/dihapus bahkan lewat SQL langsung; penghapusan akun menunggu semua aset kembali.

## Belum (daftar yang saya tahu)
| Item | Catatan |
|---|---|
| Lampiran foto/dokumen; vendor, model, hierarki asset, bulk create | Fase 1.3/1.7 |
| Transfer + berita acara serah terima | CUS-003/005 |
| API key, webhook, integrasi ERP | Ditunda: belum ada sistem tujuan (lihat PRD AD-11) |
| Jadwal/sampling stocktake, mode offline | STK-006, P2 |
| Entri penyesuaian penyusutan, penyusutan fiskal | Koreksi periode tertutup belum bisa |
| Uji di perangkat nyata untuk scan kamera | Kode ada, belum dicoba pada ponsel |
| Deploy ke server nyata (Coolify), email SMTP nyata, banyak pengguna bersamaan, beberapa instance API, browser selain Chromium, uji penetrasi pihak ketiga | Belum pernah dijalankan |
| Validasi aturan akuntansi oleh akuntan klien | Konvensi dan rumus ada di `06`/`08`, harus dikonfirmasi sebelum dipakai sebagai pembukuan |
| Nilai bawaan hasil rename (`staging.annabadigital.io`, `deploy@your-vps-host`) | Ganti sebelum deploy |
| Toast menutupi tombol menu baris terakhir selama beberapa detik | Masalah UX kecil bawaan template |

## Catatan lingkungan
Node 22, .NET 10, dan PostgreSQL portabel dipasang di folder pengguna (`~/.node22`, `~/.dotnet`, `~/.pg16`); detail di `03-environment.md`. PostgreSQL lokal (port 5433) tanpa password, hanya untuk dev. Belum ada yang di-push ke GitHub.

# Laporan kemajuan — Annaba Asset

Tanggal: 2026-11-09 · Branch: `feature/asset-management` (belum di-push) · Basis: template Annaba Identity & Access

## Kesimpulan jujur
Semua fitur di PRD yang tidak bergantung pada sistem luar sudah dibuat dan terverifikasi di mesin dev: Fase 0–6, lampiran, vendor/model/komponen, transfer + berita acara, koreksi penyusutan untuk bulan tertutup, serta pemeriksaan acak dan jadwal stock opname. **Siap untuk staging dan UAT, belum saya sebut production ready**: yang tersisa adalah hal yang hanya bisa dibuktikan di lingkungan nyata (deploy, SMTP, ponsel, banyak pengguna, uji penetrasi) dan beberapa fitur yang sengaja ditunda (lihat "Belum").

## Bukti (dijalankan pada PostgreSQL 16.6 lokal, 2026-11-09)
| Pemeriksaan | Hasil |
|---|---|
| `npm run typecheck`, `npm test` | Hijau (36 tes unit UI) |
| `npm run lint` | 0 error, 5 peringatan `<img>` (foto asset dilayani API berotentikasi, jadi tidak memakai `next/image`) |
| `npm run build`, `dotnet build` | Hijau |
| Tes backend penuh (xUnit, PostgreSQL asli) | **418 lulus, 0 gagal** (naik dari 398: katalog vendor/model, transfer + berita acara, koreksi penyusutan, sampling/jadwal stocktake, lampiran) |
| Playwright penuh (template + asset) | **122 lulus, 1 gagal pada putaran penuh**: `mfa.spec.ts` (tes TOTP milik template, peka waktu). Dijalankan ulang sendirian: lulus. Saya anggap goyah, bukan rusak, tetapi belum saya tuntaskan penyebabnya |
| Beban 100.000 asset (satu organisasi, diukur sebelum batch fitur ini) | daftar 41–58 ms, pencarian teks 167 ms, ringkasan 297 ms; angka lengkap di `08-operations.md`. Tidak diukur ulang setelah kolom vendor/model/parent ditambahkan |

## Yang sudah jadi
| Fase | Isi | Status |
|---|---|---|
| 0 | Keputusan, rebrand, desain, kerangka | Selesai |
| 1 | Master data, register, tag otomatis, label QR, impor/ekspor CSV, ringkasan, lampiran foto/dokumen, vendor, model, komponen (hierarki), duplikat, bulk create | Selesai |
| 2 | Lifecycle, check-out/in, **transfer**, **berita acara serah terima (cetak + konfirmasi penerima)**, Aset Saya, permintaan, laporan rusak/hilang, approval, fulfilment, email, offboarding | Selesai |
| 3 | Stocktake: bekukan, scan (USB/ketik/kamera), selisih, rekonsiliasi, tutup, ekspor, **pemeriksaan acak (sampling)**, **jadwal otomatis** | Selesai (sisa: mode offline) |
| 4 | Work order, checklist, biaya, jadwal preventif + worker, KPI | Selesai |
| 5 | Kebijakan penyusutan, run bulanan idempoten, tutup periode, **koreksi bertanda untuk bulan tertutup**, disposal dengan approver kedua, ekspor | Selesai (sisa: penyusutan fiskal) |
| 6 | 6 laporan standar + ekspor CSV berizin | Selesai (API key/webhook ditunda) |
| 7 | Indeks trigram dan parsial, trigger append-only (`audit_events`, `asset_events`, `depreciation_entries`, `depreciation_adjustments`), runbook, README | Sebagian |

Aturan perilaku fitur tambahan ada di [09-feature-notes.md](09-feature-notes.md).

## Keamanan dan kualitas yang dibuktikan tes
Isolasi antar organisasi di setiap modul; izin per endpoint (deny by default); biaya/nilai tidak dikirim tanpa izin (daftar, ekspor, ringkasan, laporan, audit, email); satu pemegang aktif, satu hitungan terbuka, satu entri penyusutan per bulan dijamin database; tag dan nomor berita acara tidak pernah ganda; kontrol versi (409); netralisasi formula pada CSV; pemohon tidak bisa memutuskan permintaannya sendiri; periode keuangan tertutup tidak bisa ditulis (koreksi masuk ke bulan berjalan, tidak bisa diubah/dihapus); hanya penerima yang bisa mengonfirmasi/membaca berita acaranya (selain yang berhak melihat register); penghapusan akun menunggu semua aset kembali.

## Belum (daftar yang saya tahu)
| Item | Catatan |
|---|---|
| API key, webhook, integrasi ERP | Ditunda: belum ada sistem tujuan (PRD AD-11) |
| Mode offline untuk stocktake | P2 |
| Penyusutan fiskal | Hanya penyusutan komersial; fiskal perlu aturan dari akuntan |
| Alur persetujuan untuk transfer | Sengaja tidak ada: yang berhak menyerahkan asset boleh memindahkannya. Berita acara adalah bukti, bukan tanda tangan elektronik berkekuatan hukum |
| Uji di perangkat nyata untuk scan kamera | Kode ada, belum dicoba pada ponsel |
| Deploy ke server nyata (Coolify), email SMTP nyata, banyak pengguna bersamaan, beberapa instance API, browser selain Chromium, uji penetrasi pihak ketiga | Belum pernah dijalankan |
| Ukur ulang performa 100k asset | Setelah kolom baru; kemungkinan kecil berubah, tetapi belum dibuktikan |
| Validasi aturan akuntansi oleh akuntan klien | Rumus dan konvensi ada di `06`/`08`/`09`; harus dikonfirmasi sebelum dipakai sebagai pembukuan |
| Nilai bawaan hasil rename (`staging.annabadigital.io`, `deploy@your-vps-host`) | Ganti sebelum deploy |
| Tes e2e MFA template goyah pada putaran panjang | Lulus bila dijalankan sendirian |
| Toast menutupi tombol menu baris terakhir selama beberapa detik | Masalah UX kecil bawaan template |

## Catatan lingkungan
Node 22, .NET 10, dan PostgreSQL portabel dipasang di folder pengguna (`~/.node22`, `~/.dotnet`, `~/.pg16`); detail di `03-environment.md`. PostgreSQL lokal (port 5433) tanpa password, hanya untuk dev. Belum ada yang di-push ke GitHub.

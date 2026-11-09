# Asset Management — Keputusan (Fase 0)

Status: **disetujui oleh PO**: "lanjutkan sesuai rekomendasi". Semua keputusan AD-01…AD-12 di PRD §10 diambil sesuai rekomendasi. Tanggal: 2026-11-09.

| ID | Keputusan yang berlaku |
|---|---|
| AD-01 | Fokus awal: perangkat IT + aset kantor umum. Kategori dan field bisa dikustom |
| AD-02 | Satu organisasi (tenant) dulu; multi-tenant dari template tetap aktif |
| AD-03 | Maintenance masuk Fase 4, bukan MVP |
| AD-04 | Finance/penyusutan masuk Fase 5 |
| AD-05 | Tag QR (kamera/scanner USB). RFID bertahap: tahap 0 (identitas tag, pencarian, hitung massal) dibangun 2026-11-10; pembaca tetap dan pelacakan menunggu pilot ([14-rfid-design.md](14-rfid-design.md)) |
| AD-06 | Penyimpanan file lewat adapter; awal disk/DB untuk foto kecil |
| AD-07 | Format tag `{PREFIX}-{TAHUN}-{URUT 6 digit}`, mis. `IT-2026-000123`. Urutan per tenant + prefix + tahun |
| AD-08 | IDR default; kode mata uang disimpan per nilai |
| AD-09 | Garis lurus + saldo menurun; fiskal = P2 |
| AD-10 | Satu pemegang aktif per asset |
| AD-11 | Integrasi awal: REST API + ekspor file |
| AD-12 | Rebrand dengan `scripts/init-project.mjs` (lihat catatan di bawah) |

## Keputusan teknis tambahan (diambil saat eksekusi)
| ID | Keputusan | Alasan |
|---|---|---|
| AT-01 | Modul asset memakai tenant yang sudah ada: semua entitas `ITenantScoped` | Isolasi data otomatis lewat query filter |
| AT-02 | Permission baru ditambahkan ke `Permissions.cs` dan di-seed; role baru ditambah ke `SystemRoles.Seed` | Pola template |
| AT-03 | Nilai uang `numeric(18,2)` + `currency char(3)` | Tidak ada float |
| AT-04 | Nomor urut tag: tabel `asset_tag_counters (tenant, prefix, year, last)` diperbarui atomik dalam transaksi pembuatan asset | Aman terhadap balapan, tanpa celah ganda |
| AT-05 | Perubahan asset memakai kolom `version` (optimistic concurrency) | Konflik edit jelas |
| AT-06 | Hapus = arsip (`archived_at`), tidak ada hard delete | Riwayat tetap utuh |
| AT-07 | Slice dikerjakan berurutan; tiap slice ditutup dengan laporan di folder ini | Cara kerja template |

## Catatan lingkungan
- Mesin dev saat Fase 0 dimulai: Node 20.16 (kurang dari 20.19 yang dibutuhkan toolchain vitest/rolldown), tidak ada .NET SDK, tidak ada Docker. Lihat `03-environment.md` untuk status dan cara menjalankan.

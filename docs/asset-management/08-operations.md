# Asset Management — Operasi (runbook)

Untuk yang men-deploy dan menjalankan Annaba Asset. Pelengkap `docs/22-staging-runbook.md` (milik template) dan `deploy/env.example`.

## 1. Sebelum deploy pertama
| Item | Tindakan |
|---|---|
| Nilai bawaan hasil rename | Ganti `staging.annabadigital.io` (di `deploy/env.example`, `deploy/docker-compose.coolify.yml`) dan `deploy@your-vps-host` (`deploy/pull-backups.sh`) dengan nilai Anda |
| Rahasia | Buat baru: `POSTGRES_PASSWORD`, `API_PROXY_KEY`, `SECURITY_CSRF_KEY`, `SECURITY_PASSWORD_PEPPER`, `SECURITY_ENCRYPTION_KEY` (jangan pakai ulang dari proyek lain) |
| Admin pertama | Isi `BOOTSTRAP_ADMIN_EMAIL`; undangan dikirim bila database belum punya user |
| Email | `EMAIL_PROVIDER=smtp` atau `resend`; tanpa email, notifikasi asset dan undangan tidak terkirim (outbox menahan) |
| Migrasi | Jalankan sebagai langkah rilis. `API_AUTOMIGRATE=true` hanya untuk start pertama dengan **satu** instance |
| PostgreSQL | Versi 16. Migrasi `AssetScale` membuat ekstensi `pg_trgm` (perlu hak `CREATE EXTENSION`, atau minta DBA menjalankannya lebih dulu) |

## 2. Tugas terjadwal (di dalam API)
| Pekerja | Fungsi | Pengaturan |
|---|---|---|
| `MaintenanceScheduler` | membuat perintah kerja preventif sebelum jatuh tempo, dan memulai stock opname yang jadwalnya sudah jatuh tempo (tidak pernah menggandakan hitungan yang masih terbuka) | `ReviewScheduler__Enabled`, `__IntervalMinutes` (60), `__StartupDelaySeconds` |
| `AccessReviewScheduler`, `AccountClosureWorker`, `RetentionWorker`, `EmailDispatcherService` | milik template | sama |

Aman dengan beberapa instance API: perintah kerja unik per (jadwal, tanggal jatuh tempo) lewat unique index, penyusutan unik per (asset, bulan). Tombol "Raise due work now" di Jadwal Perawatan menjalankan pembuatan itu sekarang untuk organisasi aktif.
**Penyusutan bulanan dijalankan manual** (Finance → Depreciation → Run depreciation) karena menutup periode adalah keputusan Finance.

## 3. Peran dan izin asset
| Peran sistem | Isi singkat |
|---|---|
| `super_admin` | semua izin |
| `asset_manager` | register, master data, serah-terima, persetujuan permintaan, stocktake (kelola), maintenance (kelola), baca keuangan, ajukan pelepasan, laporan + ekspor, lihat biaya |
| `asset_custodian` | daftarkan/ubah asset, impor, serah-terima, setujui permintaan, hitung stocktake, baca maintenance dan laporan. Tanpa biaya, tanpa arsip |
| `technician` | baca asset dan maintenance, kerjakan perintah kerja yang ditugaskan, catat biaya |
| `finance_controller` | baca asset + biaya, atur kebijakan penyusutan, jalankan dan tutup periode, setujui pelepasan, laporan |
| `security_auditor` | baca register, biaya, stocktake, keuangan, laporan |
| `user` | Aset Saya, ajukan permintaan, laporkan masalah |

Izin kritis (hanya diberikan sengaja): `assets.view_cost`, `finance.manage`, `disposal.approve`, `stocktake.manage`.

## 4. Data yang tidak bisa diubah
- `audit_events`, `asset_events`, `depreciation_entries`: trigger database menolak UPDATE/DELETE/TRUNCATE (retensi audit memakai konteks khusus milik template).
- Periode keuangan yang ditutup tidak bisa ditulis ulang. Koreksi dilakukan dengan entri penyesuaian (**belum ada**, lihat batasan).
- Asset tidak pernah dihapus: arsip atau `Disposed`.

## 5. Backup dan pemulihan
Gunakan `deploy/pull-backups.sh` (dump harian, simpan 14 hari). Semua data asset ada di database yang sama. Uji pemulihan ke database kosong sebelum go-live: `pg_restore`, lalu jalankan API (migrasi idempoten) dan cek jumlah baris `assets`, `asset_events`, `depreciation_entries`.

## 6. Performa (diukur 2026-11-09, PostgreSQL 16 lokal, 100.000 asset dalam satu organisasi, setelah `ANALYZE`)
| Permintaan | Median |
|---|---|
| daftar terbaru / halaman 40 / urut nama | 54 / 51 / 41 ms |
| pencarian teks ("needle", ±1.000 hasil) | 167 ms |
| filter status / kategori | 26 / 58 ms |
| ringkasan register | 297 ms |
| laporan per lokasi / garansi | 71 / 33 ms |
Target PRD (p95 < 300 ms untuk daftar) terpenuhi untuk daftar dan pencarian; ringkasan mendekati batas dan bisa di-cache per organisasi bila perlu. Ulangi dengan `ASSET_SCALE_ROWS=100000 dotnet test --filter AssetScaleTests`. Setelah impor besar, jalankan `ANALYZE assets`.

## 7. Batasan yang diketahui (belum production ready penuh)
- Belum ada: lampiran foto/dokumen; vendor, model, hierarki asset, bulk create; transfer dan berita acara serah terima; API key/webhook/integrasi ERP; jadwal dan sampling stocktake; mode offline; entri penyesuaian penyusutan; penyusutan fiskal.
- Pemindaian kamera memakai `BarcodeDetector` (Chrome/Edge/Android) dan belum diuji di perangkat nyata. Scanner USB dan ketik manual teruji.
- Belum diuji: deploy ke server sungguhan (Coolify), email lewat SMTP nyata, beban banyak pengguna bersamaan, beberapa instance API sekaligus, browser selain Chromium, uji penetrasi pihak ketiga.
- Aturan akuntansi (konvensi bulan pertama penuh, saldo menurun ganda, ambang kapitalisasi) harus divalidasi akuntan klien sebelum angka dipakai sebagai pembukuan.
- Isi email asset tidak memuat biaya; email berisi tautan ke aplikasi.

## 8. Pemecahan masalah
| Gejala | Penyebab/tindakan |
|---|---|
| Migrasi gagal di `CREATE EXTENSION pg_trgm` | beri hak, atau jalankan `CREATE EXTENSION pg_trgm;` sebagai superuser lalu ulangi |
| Pencarian asset lambat | `ANALYZE assets;` dan pastikan index `ix_assets_*_trgm` ada |
| Stock opname terjadwal tidak mulai | cek `ReviewScheduler__Enabled`, apakah masih ada hitungan terbuka (jadwal menunggu), dan log `Scheduled stocktakes started`; atau panggil `POST /api/stocktake-schedules/run` |
| Perintah kerja preventif tidak muncul | cek `ReviewScheduler__Enabled`, log `Preventive work orders created`, atau tekan "Raise due work now" |
| Tidak ada email | outbox email: halaman Admin → Email Delivery; cek penyedia dan kredensial |
| "A count is already open" | tutup atau selesaikan hitungan yang terbuka (satu per organisasi) |
| Penyusutan menolak bulan | bulan itu sudah ditutup; hanya bulan terbuka yang bisa dijalankan |

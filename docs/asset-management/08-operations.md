# Asset Management — Operasi (runbook)

Untuk yang men-deploy dan menjalankan Annaba Asset. Pelengkap `docs/22-staging-runbook.md` (milik template) dan `deploy/env.example`.

## 1. Sebelum deploy pertama
| Item | Tindakan |
|---|---|
| Nilai bawaan hasil rename | Ganti `staging.annabadigital.io` (di `deploy/env.example`, `deploy/docker-compose.coolify.yml`) dan `deploy@your-vps-host` (`deploy/pull-backups.sh`) dengan nilai Anda |
| Rahasia | Buat baru: `POSTGRES_PASSWORD`, `API_PROXY_KEY`, `SECURITY_CSRF_KEY`, `SECURITY_PASSWORD_PEPPER`, `SECURITY_ENCRYPTION_KEY` (jangan pakai ulang dari proyek lain) |
| Admin pertama | Isi `BOOTSTRAP_ADMIN_EMAIL`; undangan dikirim bila database belum punya user |
| Email | `EMAIL_PROVIDER=smtp` atau `resend`; tanpa email, notifikasi asset dan undangan tidak terkirim (outbox menahan) |
| Migrasi | Layanan `migrate` di compose (sekali per deploy, sebagai pemilik DB). API berjalan sebagai role `annaba_app` tanpa hak DDL; passwordnya (`SERVICE_PASSWORD_APPDB`) dibuat otomatis oleh Coolify |
| IP klien | `FORWARDED_FOR_HOPS`: jumlah reverse proxy di depan UI (1 = Traefik Coolify, 2 = Cloudflare + Traefik). IP diambil dari `X-Forwarded-For` dihitung dari kanan; nilai yang salah = batas login/audit memakai IP yang salah |
| CSP | `CSP_MODE=report-only` dulu, `enforce` setelah log bersih |
| PostgreSQL | Versi 16. Migrasi `AssetScale` membuat ekstensi `pg_trgm` (perlu hak `CREATE EXTENSION`, atau minta DBA menjalankannya lebih dulu) |

## 2. Tugas terjadwal (di dalam API)
| Pekerja | Fungsi | Pengaturan |
|---|---|---|
| `MaintenanceScheduler` | membuat perintah kerja preventif sebelum jatuh tempo (tanggal atau km/jam), memulai stock opname yang jadwalnya sudah jatuh tempo (tidak pernah menggandakan hitungan yang masih terbuka), dan mengirim pengingat dokumen berjangka (STNK, pajak, KIR, asuransi), sekali per tanggal berakhir | `ReviewScheduler__Enabled`, `__IntervalMinutes` (60), `__StartupDelaySeconds` |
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
- Periode keuangan yang ditutup tidak bisa ditulis ulang. Koreksi dilakukan dengan entri penyesuaian bertanda (`depreciation_adjustments`, juga append-only).
- Asset tidak pernah dihapus: arsip atau `Disposed`.

## 5. Backup, pemulihan, migrasi, kesiapan
- **Backup**: layanan `backup` di compose membuat dump `pg_dump -Fc` tiap `BACKUP_INTERVAL_HOURS` (bawaan **6 jam**), simpan `BACKUP_KEEP_DAYS` hari. Volume yang sama dengan VPS **tidak** selamat bila VPS hilang: jalankan `deploy/pull-backups.sh` dari komputer lain (atau dari penjadwal di luar VPS) supaya ada salinan di luar mesin. Simpan juga rahasia (`SECURITY_ENCRYPTION_KEY`, `SECURITY_PASSWORD_PEPPER`, `POSTGRES_PASSWORD`): dump tanpa kunci enkripsi tidak bisa membuka rahasia MFA dan webhook.
- **Target yang disarankan** (keputusan Anda, bukan jaminan): RPO ≤ 6 jam (data yang hilang paling banyak selama satu interval backup), RTO ≤ 2 jam (waktu menyiapkan Postgres baru, memulihkan dump, dan menjalankan API). Angka ini baru **perkiraan**; ukur di VPS Anda lewat latihan di bawah.
- **Latihan pemulihan** (`deploy/restore-drill.sh`): memulihkan dump terbaru ke database sementara, membandingkan jumlah baris tabel utama dan riwayat migrasi dengan sumber, memeriksa trigger append-only ikut pulih, lalu menghapus database sementara. Kode keluar bukan nol = jangan percaya backup itu. Jalankan sebelum go-live, lalu minimal sebulan sekali dan setiap mengubah pengaturan backup. Dicoba di mesin dev terhadap database demo (79 asset, 1.512 entri penyusutan): lulus, pulih dalam 1–2 detik. **Belum dijalankan terhadap dump dan VPS produksi.**
- **Migrasi sebagai langkah terpisah**: layanan `migrate` menjalankan `dotnet AnnabaAsset.Api.dll --migrate` sebagai pemilik database (menerapkan migrasi, mengisi data acuan, membuat/memperbarui role `annaba_app` dengan hak baca/tulis baris saja), lalu keluar; `api` menunggu sampai langkah ini sukses. `Api__AutoMigrate` selalu `false` di compose. Migrasi bersifat aditif; **tidak ada skrip rollback skema**: rollback = deploy kode lama (kompatibel karena aditif) atau pulihkan backup sebelum migrasi. Ambil dump manual sebelum rilis yang menambah migrasi. Setelah `pg_restore` (yang memakai `--no-privileges`), deploy ulang agar hak `annaba_app` diberikan lagi.
- **Kesiapan**: `/health` = proses hidup; `/health/ready` = basis data menjawab dan tidak ada migrasi tertunda (503 bila tidak). Health check container memakai `/health/ready`, jadi "sehat" berarti benar-benar bisa menerima pekerjaan. Pasang pemantau uptime pada `/login` dan `/health/ready`.

## 6. Performa (diukur 2026-11-09, PostgreSQL 16 lokal, 100.000 asset dalam satu organisasi, setelah `ANALYZE`)
| Permintaan | Median |
|---|---|
| daftar terbaru / halaman 40 / urut nama | 21 / 23 / 24 ms |
| pencarian teks ("needle", ±1.000 hasil) | 27 ms |
| filter status / kategori | 12 / 24 ms |
| ringkasan register | 160 ms |
| analitik: register / custody / keuangan | 419 / 7 / 204 ms |
| **dasbor** (semua analitik sekaligus) | 705 ms (terburuk 922 ms) |
| laporan per lokasi / garansi | 56 / 20 ms |
Target PRD (p95 < 300 ms untuk daftar) terpenuhi untuk daftar dan pencarian. Dasbor dan analitik register menjalankan belasan agregat; di 100.000 asset masih di bawah 1 detik. Bila lebih besar atau lebih ramai, simpan hasil ringkasannya (cache 30–60 detik per organisasi) sebelum menambah perangkat keras. Ulangi dengan `ASSET_SCALE_ROWS=100000 dotnet test --filter AssetScaleTests`. Setelah impor besar, jalankan `ANALYZE assets`.

**Beban serentak dan beberapa instance (diukur di mesin dev, satu PostgreSQL, dua host API di proses yang sama):** 60 orang × 12 permintaan campuran (daftar, detail, dasbor, ringkasan, buat asset, daftar stocktake) = 720 permintaan dalam 4,5 detik, tanpa kesalahan server; median 64 ms, p95 1,5 detik, terburuk 3,2 detik; semua asset yang dikonfirmasi ada dan tag tidak ada yang ganda. Tes `MultiInstanceTests` membuktikan di dua instance sekaligus: sesi dari satu instance diterima yang lain; 60 pendaftaran paralel menghasilkan tag unik berurutan; dari 8 serah-keluar bersamaan hanya satu menang; jadwal stocktake jatuh tempo memulai tepat satu hitungan; webhook dari antrean yang sama dikirim tepat sekali; batas laju API key dihitung bersama. Ini simulasi di satu mesin, **bukan** uji beban di server sungguhan.

## 7. Batasan yang diketahui (belum production ready penuh)
- Tidak dibuat: integrasi bawaan ke ERP tertentu (tersedia API baca-saja dan webhook generik, lihat `10-integration-api.md`), penyusutan fiskal dengan konvensi lanjutan (prorata bulan pertama, penggantian ke garis lurus), mode offline untuk modul selain pemindaian stocktake (halaman harus sudah terbuka; tidak di-cache karena kebijakan keamanan service worker).
- Pemindaian kamera memakai `BarcodeDetector` (Chrome/Edge/Android) dan belum diuji di perangkat nyata. Scanner USB dan ketik manual teruji.
- Belum dijalankan (perlu lingkungan nyata): deploy ke server sungguhan (Coolify), email lewat SMTP nyata, uji beban di server sungguhan, uji penetrasi pihak ketiga. Firefox dan WebKit terpasang di mesin dev tetapi tidak bisa dijalankan di sana (butuh komponen runtime Windows yang tidak bisa dipasang tanpa hak admin), sehingga **hanya Chromium yang teruji**; jalankan `E2E_BROWSER=firefox npx playwright test` (atau `webkit`) di mesin yang bisa.
- Aturan akuntansi dan pajak (konvensi bulan pertama penuh, saldo menurun ganda, ambang kapitalisasi, golongan fiskal) harus divalidasi akuntan/konsultan pajak klien sebelum angka dipakai sebagai pembukuan atau pelaporan.
- Isi email dan webhook asset tidak memuat biaya; email berisi tautan ke aplikasi.
- Batas laju API key dan antrean webhook memakai PostgreSQL; tidak ada penyeimbang beban khusus yang diuji.

## 8. Pemecahan masalah
| Gejala | Penyebab/tindakan |
|---|---|
| Migrasi gagal di `CREATE EXTENSION pg_trgm` | beri hak, atau jalankan `CREATE EXTENSION pg_trgm;` sebagai superuser lalu ulangi |
| Pencarian asset lambat | `ANALYZE assets;` dan pastikan index `ix_assets_*_trgm` ada |
| Stock opname terjadwal tidak mulai | cek `ReviewScheduler__Enabled`, apakah masih ada hitungan terbuka (jadwal menunggu), dan log `Scheduled stocktakes started`; atau panggil `POST /api/stocktake-schedules/run` |
| Perintah kerja preventif tidak muncul | cek `ReviewScheduler__Enabled`, log `Preventive work orders created`, atau tekan "Raise due work now" |
| Pengingat STNK/pajak/KIR tidak terkirim | cek `ReviewScheduler__Enabled`, log `Document renewal reminders sent`, pengiriman email, dan apakah tanggal itu sudah pernah diingatkan (`asset_renewals.reminded_for`); atau panggil `POST /api/renewals/remind` |
| Tidak ada email | outbox email: halaman Admin → Email Delivery; cek penyedia dan kredensial |
| "A count is already open" | tutup atau selesaikan hitungan yang terbuka (satu per organisasi) |
| Penyusutan menolak bulan | bulan itu sudah ditutup; hanya bulan terbuka yang bisa dijalankan |

# Deploy ke Coolify — asset.annabadigital.io

Status (2026-11-24): **sudah berjalan di `https://asset.annabadigital.io`** (halaman masuk menjawab 200 pada tanggal ini; kapan dan dari commit mana dideploy tidak tercatat di dokumen ini). Kalimat sebelumnya, "artefak siap, belum ada yang dideploy", benar saat ditulis dan sudah tidak berlaku. Aplikasi ini berdiri sendiri dan **tidak tersambung ke Annaba Core/Workspace**; produk Asset untuk platform adalah repositori `annaba-saas-asset` (`assets.annabadigital.io`). Langkah di bawah adalah catatan cara pemasangannya. Dashboard Coolify: `coolify.annabadigital.io`. Target UI: `https://asset.annabadigital.io` (hanya UI yang publik; API dan PostgreSQL hanya di jaringan compose, UI mem-proxy `/api/*`).

## Yang sudah disiapkan di repo
- `deploy/docker-compose.coolify.yml` — UI + API + PostgreSQL 16 + layanan backup + layanan `migrate` sekali jalan, healthcheck, domain `asset.annabadigital.io`, pengatur tugas terjadwal dan pengirim webhook, `Integrations__AllowPrivateTargets=false`.
- `deploy/env.example` — daftar variabel. `deploy/.env.asset` (di mesin pemelihara, **tidak** di git) berisi rahasia yang sudah dibangkitkan (password database, kunci proxy, kunci CSRF, pepper, kunci enkripsi). Kolom SMTP dan `BOOTSTRAP_ADMIN_EMAIL` sengaja kosong: isi sendiri.
- Aplikasi menolak start di Production bila konfigurasi tidak aman (origin bukan https, kunci kosong/pendek, kunci enkripsi bawaan dev, email "console", `SeedDevUsers`, `AllowPrivateTargets`).

## Langkah (≈ 20 menit)
1. **Kode ke `main`.** Pekerjaan ada di cabang lokal `feature/asset-management` (belum di-push). Push cabang itu, buka PR, gabungkan ke `main` (atau ubah branch di Coolify ke cabang tersebut).
2. **DNS.** Rekor A `asset.annabadigital.io` → IP VPS Coolify (sama dengan `coolify.annabadigital.io`).
3. **Resource baru di Coolify.** New Resource → *Docker Compose* → repo `luthfansaliem/annaba-asset-system` → branch `main` → Base Directory `/` → Compose file `/deploy/docker-compose.coolify.yml`.
4. **Environment Variables.** Tempel isi `deploy/.env.asset`. Password role `annaba_app` (`SERVICE_PASSWORD_APPDB`) dibuat otomatis oleh Coolify, tidak perlu diisi. Tambahkan `FORWARDED_FOR_HOPS` (`1` bila hanya Traefik Coolify; `2` bila DNS diproksikan Cloudflare) dan `CSP_MODE=report-only`. Lengkapi: `EMAIL_FROM` (alamat/domain yang diizinkan penyedia SMTP), `SMTP_HOST/USERNAME/PASSWORD` (atau `EMAIL_PROVIDER=resend` + `RESEND_API_KEY`), dan `BOOTSTRAP_ADMIN_EMAIL` (Super Admin pertama menerima undangan di sana saat database masih kosong).
5. **Domain.** Pada layanan `ui` (port 3000) isi `https://asset.annabadigital.io`. **Jangan** beri domain pada `api` atau `db`. Coolify menerbitkan sertifikat.
6. **Deploy.** Layanan `migrate` jalan lebih dulu sebagai pemilik database: menerapkan migrasi, mengisi data acuan, mengirim undangan admin pertama, dan membuat/memperbarui role `annaba_app`; lalu berhenti (status *exited 0* itu normal). `api` baru start setelahnya dan terhubung sebagai `annaba_app` (hanya baca/tulis baris: tidak bisa mengubah skema atau mematikan trigger append-only). Tidak ada lagi `API_AUTOMIGRATE`.
7. **Verifikasi.** `https://asset.annabadigital.io/login` → 200; `/api/auth/me` → 401 tanpa sesi; `/api/integration/v1/assets` → 401; terima undangan admin, masuk, buka Dasbor, buat kategori dan satu asset, cetak label; Admin → Email Delivery menunjukkan email terkirim.
8. **Setelah hidup.** Setelah beberapa hari tanpa baris `[csp-violation]` di log `ui`, set `CSP_MODE=enforce` lalu redeploy. Aktifkan MFA untuk Super Admin; Administrasi → Kebijakan Keamanan; backup: salin `annaba-asset-backups` ke luar VPS (`deploy/pull-backups.sh`, atur `VPS_HOST`) dan **uji pulihkan ke database kosong** sebelum dipakai sungguhan; pasang pemantau uptime pada `/login`; atur notifikasi Coolify untuk container tidak sehat.

## Rahasia yang tidak boleh hilang
`SECURITY_ENCRYPTION_KEY` (menghilangkan rahasia MFA dan rahasia webhook terenkripsi bila hilang), `SECURITY_PASSWORD_PEPPER` (mengubahnya membatalkan semua password), `POSTGRES_PASSWORD`. Simpan di pengelola kata sandi.

## Pembaruan dan pemulihan
Deploy ulang dari Coolify membangun image baru; layanan `migrate` menerapkan migrasi baru sebelum `api` start. Rollback kode: deploy commit sebelumnya (migrasi baru bersifat aditif; untuk membatalkan skema, pulihkan backup). Pulihkan data: jalankan `deploy/restore-drill.sh` (memulihkan dump terbaru ke database sementara dan membandingkannya) sebagai latihan; untuk pemulihan sungguhan, `pg_restore` ke database kosong lalu deploy ulang (layanan `migrate` memberi ulang hak `annaba_app`, karena dump dipulihkan dengan `--no-privileges`); lihat `08-operations.md` §5 untuk RPO/RTO yang disarankan dan batasannya. Salinan backup di luar VPS (`deploy/pull-backups.sh`) wajib.

## Sudah diuji lokal (2026-11-11, macOS + Docker Desktop)
Compose ini dijalankan utuh dalam mode Production dengan rahasia asli: kedua image ter-build, `migrate` lalu `api` → healthy, undangan admin dan reset password terkirim lewat SMTP STARTTLS (Mailpit), login dengan cookie `__Host-sid`, buat kategori + asset lewat role `annaba_app`, CSP `enforce`, batas login per-IP lewat Traefik tidak bisa diakali dengan `X-Forwarded-For` palsu, backup otomatis + `restore-drill.sh` lulus.

## Belum diuji
Coolify sungguhan, sertifikat TLS, SMTP nyata, backup/restore di VPS, dan beban di server sungguhan.

# Deploy ke Coolify — asset.annabadigital.io

Status: **artefak siap, belum ada yang dideploy.** Dashboard Coolify: `coolify.annabadigital.io`. Target UI: `https://asset.annabadigital.io` (hanya UI yang publik; API dan PostgreSQL hanya di jaringan compose, UI mem-proxy `/api/*`).

## Yang sudah disiapkan di repo
- `deploy/docker-compose.coolify.yml` — UI + API + PostgreSQL 16 + layanan backup, healthcheck, domain `asset.annabadigital.io`, pengatur tugas terjadwal dan pengirim webhook, `Integrations__AllowPrivateTargets=false`.
- `deploy/env.example` — daftar variabel. `deploy/.env.asset` (di mesin pemelihara, **tidak** di git) berisi rahasia yang sudah dibangkitkan (password database, kunci proxy, kunci CSRF, pepper, kunci enkripsi). Kolom SMTP dan `BOOTSTRAP_ADMIN_EMAIL` sengaja kosong: isi sendiri.
- Aplikasi menolak start di Production bila konfigurasi tidak aman (origin bukan https, kunci kosong/pendek, kunci enkripsi bawaan dev, email "console", `SeedDevUsers`, `AllowPrivateTargets`).

## Langkah (≈ 20 menit)
1. **Kode ke `main`.** Pekerjaan ada di cabang lokal `feature/asset-management` (belum di-push). Push cabang itu, buka PR, gabungkan ke `main` (atau ubah branch di Coolify ke cabang tersebut).
2. **DNS.** Rekor A `asset.annabadigital.io` → IP VPS Coolify (sama dengan `coolify.annabadigital.io`).
3. **Resource baru di Coolify.** New Resource → *Docker Compose* → repo `luthfansaliem/annaba-asset-system` → branch `main` → Base Directory `/` → Compose file `/deploy/docker-compose.coolify.yml`.
4. **Environment Variables.** Tempel isi `deploy/.env.asset`. Lengkapi: `EMAIL_FROM` (alamat/domain yang diizinkan penyedia SMTP), `SMTP_HOST/USERNAME/PASSWORD` (atau `EMAIL_PROVIDER=resend` + `RESEND_API_KEY`), dan `BOOTSTRAP_ADMIN_EMAIL` (Super Admin pertama menerima undangan di sana saat database masih kosong).
5. **Domain.** Pada layanan `ui` (port 3000) isi `https://asset.annabadigital.io`. **Jangan** beri domain pada `api` atau `db`. Coolify menerbitkan sertifikat.
6. **Deploy.** Pertama kali `API_AUTOMIGRATE=true` dengan **satu** instance API (migrasi + seed peran). Setelah berjalan boleh tetap true (migrasi idempoten).
7. **Verifikasi.** `https://asset.annabadigital.io/login` → 200; `/api/auth/me` → 401 tanpa sesi; `/api/integration/v1/assets` → 401; terima undangan admin, masuk, buka Dasbor, buat kategori dan satu asset, cetak label; Admin → Email Delivery menunjukkan email terkirim.
8. **Setelah hidup.** Aktifkan MFA untuk Super Admin; Administrasi → Kebijakan Keamanan; backup: salin `annaba-asset-backups` ke luar VPS (`deploy/pull-backups.sh`, atur `VPS_HOST`) dan **uji pulihkan ke database kosong** sebelum dipakai sungguhan; pasang pemantau uptime pada `/login`; atur notifikasi Coolify untuk container tidak sehat.

## Rahasia yang tidak boleh hilang
`SECURITY_ENCRYPTION_KEY` (menghilangkan rahasia MFA dan rahasia webhook terenkripsi bila hilang), `SECURITY_PASSWORD_PEPPER` (mengubahnya membatalkan semua password), `POSTGRES_PASSWORD`. Simpan di pengelola kata sandi.

## Pembaruan dan pemulihan
Deploy ulang dari Coolify membangun image baru; migrasi berjalan otomatis. Rollback kode: deploy commit sebelumnya (migrasi baru bersifat aditif; untuk membatalkan skema, pulihkan backup). Pulihkan data: jalankan `deploy/restore-drill.sh` (memulihkan dump terbaru ke database sementara dan membandingkannya) sebagai latihan; untuk pemulihan sungguhan, `pg_restore` ke database kosong lalu jalankan API. Migrasi bisa dijalankan terpisah (`dotnet AnnabaAsset.Api.dll --migrate`, set `API_AUTOMIGRATE=false`); lihat `08-operations.md` §5 untuk RPO/RTO yang disarankan dan batasannya. Salinan backup di luar VPS (`deploy/pull-backups.sh`) wajib.

## Belum diuji (tidak mungkin dari mesin pengembangan)
Build image Docker (Docker tidak ada di mesin dev; Dockerfile mengikuti pola template yang sudah pernah dibangun), sertifikat TLS, SMTP nyata, backup/restore di VPS (latihan pemulihan hanya dicoba di mesin dev terhadap database demo), dan beban di server sungguhan.

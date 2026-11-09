# Laporan kemajuan — Annaba Asset

Tanggal: 2026-11-09 · Branch: `feature/asset-management` (**belum di-push**; GitHub baru berisi `main` bawaan template) · Basis: template Annaba Identity & Access

## Kesimpulan jujur
Semua fitur di PRD yang bisa dibuat tanpa sistem luar sudah ada dan terverifikasi di mesin dev: Fase 0–6, lampiran, vendor/model/komponen, transfer + berita acara, koreksi dan penyusutan fiskal, sampling/jadwal/offline stock opname, analitik per modul + dasbor aset, API key baca-saja + webhook bertanda tangan, dan beban/serentak/dua-instance. Satu tinjauan keamanan terpisah atas kode baru menemukan 12 hal; yang terbukti sudah diperbaiki dan dites.

**Saya tetap tidak menyebutnya "production ready" tanpa syarat.** Yang belum bisa dibuktikan dari mesin ini: build image Docker dan deploy sungguhan di Coolify (artefak dan runbook siap, project "Annaba Asset" sudah dibuat di Coolify, belum ada resource/deploy), SMTP nyata, Firefox/Safari, uji beban di server sungguhan, uji penetrasi pihak ketiga, dan validasi aturan akuntansi/pajak oleh akuntan. Dengan syarat itu, aplikasi siap untuk **staging dan UAT di domain nyata**.

## Bukti (PostgreSQL 16.6 lokal, 2026-11-09)
| Pemeriksaan | Hasil |
|---|---|
| `tsc`, `npm test`, `npm run lint`, `npm run build`, `dotnet build` | Hijau (41 tes unit UI; 0 error lint) |
| Tes backend penuh (xUnit, PostgreSQL asli) | **454 lulus, 0 gagal** |
| Playwright penuh (template + asset, Chromium) | **137 lulus, 2 gagal pada putaran penuh**: `mfa.spec.ts` (tes TOTP milik template; gagal di putaran penuh, lulus 5/5 bila diulang sendiri; penyebab belum dipastikan, dugaan: ketergantungan urutan/pembatas laju) dan axe `/admin/integrations` (lulus bila diulang, terang dan gelap, dengan atau tanpa data; penyebab belum dipastikan). Keduanya tidak reprodusibel sendirian; saya tidak menyebutnya "beres" |
| Aksesibilitas axe WCAG A/AA, terang + gelap, semua halaman baru | Lulus (analitik, integrasi, fiskal) |
| Beban 100.000 asset | daftar 21 ms, pencarian 27 ms, ringkasan 160 ms, dasbor 705 ms (angka di `08-operations.md`) |
| 60 pengguna serentak × 12 permintaan di dua instance API | 720 permintaan, 0 kesalahan server, p95 1,5 dtk, tidak ada tag ganda |
| Dua instance sekaligus | sesi lintas-instance, penomoran tag, hand-out balapan (satu menang), jadwal (satu hitungan), webhook (tepat sekali), batas laju bersama: semua lulus |

## Yang sudah jadi
Register (kategori + kolom khusus, lokasi, pusat biaya, vendor, model, komponen, duplikat, bulk, lampiran, label QR, impor/ekspor CSV), Custody (check-out/in, **transfer**, **berita acara**, Aset Saya, permintaan, laporan, approval, email, offboarding), Stocktake (pindai USB/ketik/kamera, selisih, rekonsiliasi, **sampling**, **jadwal**, **offline**), Maintenance (work order, checklist, biaya, jadwal preventif, KPI), Finance (penyusutan komersial, run bulanan, tutup periode, **koreksi bertanda**, **penyusutan fiskal**, disposal dua orang), Laporan (6 standar + CSV), **Analitik** per modul dan dasbor khusus aset, **Integrasi** (API key baca-saja, webhook), Indonesia/Inggris. Aturan perilaku: `09-feature-notes.md`; integrasi: `10-integration-api.md`; deploy: `11-deploy-coolify.md`.

## Belum / batasan yang saya tahu
| Item | Catatan |
|---|---|
| Deploy ke Coolify | Project "Annaba Asset" dibuat; belum ada resource. Butuh: push kode ke GitHub, DNS `asset.annabadigital.io`, isi SMTP dan `BOOTSTRAP_ADMIN_EMAIL`, tempel variabel dari `deploy/.env.asset` |
| Build image Docker | Tidak bisa dijalankan di mesin dev (tidak ada Docker); Dockerfile mengikuti pola template |
| Firefox dan WebKit | Terpasang tetapi tidak bisa jalan di mesin dev (komponen runtime Windows); hanya Chromium teruji. Jalankan `E2E_BROWSER=firefox npx playwright test` di mesin yang bisa |
| Scan kamera di ponsel | Kode ada; belum dicoba di perangkat |
| Aturan akuntansi dan pajak | Konvensi komersial dan golongan fiskal harus divalidasi akuntan/konsultan pajak (konvensi lanjutan fiskal tidak dimodelkan) |
| Keuangan menampilkan biaya untuk `finance.read` | Konsisten dengan semua peran bawaan; peran khusus "finance tanpa biaya" butuh perubahan kebijakan dulu |
| Run penyusutan bersamaan persis dengan koreksi | Jendela sangat sempit bisa melewati batas biaya−residu; periksa angka setelah koreksi besar |
| Dasbor 705 ms di 100.000 asset | Layak; tambahkan cache 30–60 dtk bila lebih besar/ramai |
| Uji penetrasi pihak ketiga, uji beban di server sungguhan | Belum |
| Tes e2e template yang goyah di putaran penuh | MFA (lihat atas) |

## Catatan lingkungan
Node 22, .NET 10, dan PostgreSQL portabel dipasang di folder pengguna (`~/.node22`, `~/.dotnet`, `~/.pg16`); detail di `03-environment.md`. PostgreSQL lokal (port 5433) tanpa password, hanya untuk dev.

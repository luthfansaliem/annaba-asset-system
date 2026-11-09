# Asset Management — dokumentasi

Produk: **Annaba Asset** (Enterprise Asset Management), dibangun di atas template Annaba Identity & Access. Dokumen `docs/01…22` adalah riwayat template IAM; folder ini khusus produk asset.

| Dokumen | Isi |
|---|---|
| [01-prd.md](01-prd.md) | PRD: riset, persona, kebutuhan per modul, rencana fase |
| [03-environment.md](03-environment.md) | Menyiapkan mesin dev, menjalankan tes, status verifikasi |
| [04-decisions.md](04-decisions.md) | Keputusan AD-01…12 (disetujui) dan keputusan teknis |
| [05-design-phase1.md](05-design-phase1.md) | Desain Fase 1: RBAC, data, API, layar |
| [06-design-phase2.md](06-design-phase2.md) | Desain Fase 2: siklus hidup, check-out/in |
| [07-design-phase3.md](07-design-phase3.md) | Desain Fase 3: stocktake |
| [08-operations.md](08-operations.md) | Runbook: deploy, tugas terjadwal, peran, backup, performa, batasan |
| [09-feature-notes.md](09-feature-notes.md) | Aturan perilaku fitur tambahan: lampiran, vendor/model/komponen, transfer + berita acara, koreksi dan penyusutan fiskal, sampling/jadwal/offline stock opname, analitik, hasil tinjauan keamanan |
| [10-integration-api.md](10-integration-api.md) | API key baca-saja dan webhook bertanda tangan: cakupan, endpoint, keamanan, pengulangan |
| [11-deploy-coolify.md](11-deploy-coolify.md) | Deploy ke Coolify (asset.annabadigital.io): langkah, rahasia, verifikasi |
| [12-demo-and-positioning.md](12-demo-and-positioning.md) | Data demo, alur presentasi ±40 menit, kekuatan vs alternatif, manfaat per peran, batasan jujur |
| [13-ai-design.md](13-ai-design.md) | Usulan rancangan AI per tenant (belum disetujui, belum ada kode): prinsip, konfigurasi tiga lapis, privasi, empat fitur, ancaman, pengujian, tahapan, keputusan terbuka |
| [14-rfid-design.md](14-rfid-design.md) | Rancangan RFID bertahap: tahap 0 (identitas tag, pencarian, hitung massal) sudah dibangun; pembaca tetap dan pelacakan menunggu pilot perangkat keras |
| [slice-1-report.md](slice-1-report.md) | Laporan & bukti Fase 1 |
| [progress-report.md](progress-report.md) | Laporan kemajuan terkini: apa yang jalan, bukti, sisa pekerjaan |

## Pelacak fase
| Fase | Status |
|---|---|
| 0 Fondasi & desain | Selesai |
| 1 Asset Register | Selesai dan terverifikasi, termasuk lampiran foto/dokumen, vendor, model, komponen (hierarki), duplikat dan bulk create |
| 2 Custody & Request | Selesai dan terverifikasi (termasuk email, offboarding, transfer antar orang, dan berita acara serah terima yang bisa dicetak dan dikonfirmasi penerima) |
| 3 Verifikasi fisik | Selesai dan terverifikasi, termasuk pemeriksaan acak (sampling) dan jadwal stock opname otomatis. Sisa: mode offline |
| 4 Maintenance | Selesai dan terverifikasi |
| 5 Finance | Selesai dan terverifikasi, termasuk koreksi bertanda untuk bulan yang sudah ditutup. Sisa: penyusutan fiskal |
| 6 Laporan | Selesai dan terverifikasi. API key/webhook ditunda (belum ada sistem tujuan) |
| 7 Hardening & rilis | Sebagian: performa 100k asset, trigger append-only, runbook. Belum: deploy nyata, uji perangkat, uji penetrasi |

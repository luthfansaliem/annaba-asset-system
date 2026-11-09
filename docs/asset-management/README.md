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
| [slice-1-report.md](slice-1-report.md) | Laporan & bukti Fase 1 |
| [progress-report.md](progress-report.md) | Laporan kemajuan terkini: apa yang jalan, bukti, sisa pekerjaan |

## Pelacak fase
| Fase | Status |
|---|---|
| 0 Fondasi & desain | Selesai |
| 1 Asset Register | 1.1, 1.2, 1.4, 1.5, 1.6 selesai dan terverifikasi. Sisa: 1.3 lampiran, 1.7 vendor/model/hierarki/bulk create |
| 2 Custody & Request | Selesai dan terverifikasi: lifecycle, check-out/in, Aset Saya, permintaan, laporan rusak/hilang, approval, fulfilment. Sisa: transfer + berita acara (CUS-003/005), notifikasi email (CUS-006), offboarding (CUS-007) |
| 3 Verifikasi fisik | Selesai dan terverifikasi (stocktake, scan, rekonsiliasi, laporan CSV). Sisa: jadwal/sampling (STK-006), offline |
| 4 Maintenance | Belum |
| 5 Finance | Belum |
| 6 Laporan & integrasi | Belum |
| 7 Hardening & rilis | Belum |

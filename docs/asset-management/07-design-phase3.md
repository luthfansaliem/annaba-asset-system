# Asset Management — Desain Fase 3 (Verifikasi fisik / stocktake)

Melengkapi PRD §6.7 (STK-001…005, AST-011).

## 1. Alur
1. **Mulai** (`stocktake.manage`): nama + cakupan opsional (lokasi beserta isinya, kategori beserta turunannya). Daftar aset yang diharapkan **dibekukan** (aset aktif berstatus In stock / In use / In maintenance, maks 20.000). Hanya satu hitungan terbuka per organisasi (unique index parsial).
2. **Hitung** (`stocktake.count`): pindai tag (scanner USB yang meniru keyboard, ketik manual, atau kamera lewat `BarcodeDetector`). QR berisi `…/a/{tag}`; server menerima tag polos maupun URL. Penghitung boleh memilih "saya menghitung di <lokasi>".
   - Ada di daftar, lokasi sama/tak disebut → **Found**; lokasi lain → **FoundElsewhere**; ditandai rusak (catatan wajib) → **Damaged**.
   - Tidak ada di daftar beku → item baru **Unexpected**.
   - Pindai ulang menimpa hasil sebelumnya dan mengulang penilaiannya.
3. **Selesai menghitung** (`stocktake.manage`): semua yang belum dihitung menjadi **Missing**. Pemindaian masih boleh dilanjutkan (barang yang muncul kembali menjadi Found).
4. **Rekonsiliasi** (`stocktake.manage`): setiap selisih (Missing, FoundElsewhere, Damaged, Unexpected) harus diselesaikan:
   | Selisih | Penyelesaian yang tersedia | Efek |
   |---|---|---|
   | FoundElsewhere / Unexpected dengan lokasi | Corrected | lokasi aset di register diperbarui + event `location_corrected` |
   | Missing | MarkedLost (alasan wajib) | aset menjadi Lost lewat aturan lifecycle (kustodian yang terbuka ditutup) |
   | Damaged | Maintenance | aset menjadi In maintenance (bila sedang dipegang: harus check-in dulu) |
   | semuanya | Explained (alasan wajib) | register tidak berubah; alasan tercatat |
5. **Tutup**: hanya bila tidak ada yang belum dihitung dan semua selisih terselesaikan. Setelah ditutup, tidak bisa dihitung ulang atau diubah.
6. **Laporan**: ringkasan (diharapkan, ditemukan %, hilang, tempat lain, rusak, tak terduga, perlu diselesaikan) dan ekspor CSV seluruh baris (sel formula dinetralkan).

## 2. Data
```
stocktakes(id, tenant_id, name, status Open|Closed, scope_location_id, scope_category_id, started_at/by, closed_at/by)
   UQ(tenant_id) WHERE status = 'Open'
stocktake_items(id, tenant_id, stocktake_id, asset_id, is_unexpected, expected_location_id, result, found_location_id,
                counted_at/by, note, resolution, resolved_at/by, resolution_note)
   UQ(stocktake_id, asset_id)
```

## 3. API
| Method & path | Permission |
|---|---|
| `GET /api/stocktakes`, `GET /{id}`, `GET /{id}/items?filter=&q=&page=`, `GET /{id}/export` | `stocktake.read` |
| `POST /api/stocktakes` (mulai), `/{id}/finish-counting`, `/{id}/items/{itemId}/resolve`, `/{id}/close` | `stocktake.manage` |
| `POST /api/stocktakes/{id}/count` | `stocktake.count` |

Filter item: `all, pending, found, missing, elsewhere, damaged, unexpected, unresolved`.

## 4. Role
`asset_manager`: read + count + manage. `asset_custodian`: read + count. `security_auditor`: read.

## 5. Batasan yang diketahui
- Pemindaian kamera memakai `BarcodeDetector` (Chrome/Edge/Android); di peramban lain tombol kamera tidak muncul dan orang memakai scanner USB atau mengetik. Belum diuji pada perangkat nyata (headless tidak punya kamera).
- Mode offline untuk menghitung belum ada (P2, butuh tinjauan keamanan karena aturan service worker).
- Penghitungan terjadwal/sampling acak (STK-006) belum ada.

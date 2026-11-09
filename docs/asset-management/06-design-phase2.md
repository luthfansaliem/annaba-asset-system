# Asset Management — Desain Fase 2 (Serah terima & siklus hidup)

Melengkapi PRD §6.4 (lifecycle) dan §6.5 (custody). Slice 2.1–2.3 (siklus hidup, check-out/in, "Aset Saya"). Permintaan asset, transfer, berita acara, dan offboarding didesain saat slicenya dimulai.

## 1. Aturan siklus hidup (LCY-001)
Satu tabel di domain (`AssetLifecycle` di `Entities/Assets.cs`), dicek ulang di dalam transaksi.

| Dari | Boleh ke |
|---|---|
| In stock | In use (hanya lewat check-out), In maintenance, Lost, Stolen, Pending disposal |
| In use | In stock (lewat check-in), In maintenance, Lost, Stolen |
| In maintenance | In stock, In use, Pending disposal, Lost, Stolen |
| Pending disposal | In stock (dibatalkan) |
| Lost / Stolen | In stock (ditemukan), Written off |

- Perlu alasan (3–500 karakter): In maintenance, Lost, Stolen, Pending disposal, Written off.
- `Disposed` belum bisa dicapai: menunggu approval Finance di Fase 5.
- Asset yang sedang dipegang hanya bisa dilaporkan **Lost/Stolen**; perubahan lain menunggu check-in. Melaporkan hilang menutup penugasan otomatis.
- Asset diarsipkan tidak bisa berubah status maupun diserahkan.

## 2. Model data
```
asset_assignments(id, tenant_id, asset_id, holder_user_id, assigned_at, assigned_by, condition_out, note_out, due_date,
                  returned_at, returned_by, condition_in, note_in)
   UQ(asset_id) WHERE returned_at IS NULL        -- satu pemegang aktif (CUS-004), ditegakkan database
   IDX(holder_user_id, returned_at) ; IDX(asset_id, assigned_at)
assets.holder_user_id (FK users)                  -- cermin penugasan terbuka, diperbarui dalam transaksi yang sama
```
Kondisi: `Good`, `Fair`, `Damaged`. Check-in dengan `Damaged` memindahkan asset ke **In maintenance**, bukan In stock.

## 3. API
| Method & path | Permission | Keterangan |
|---|---|---|
| `GET /api/assets/holders?q=` | `assets.assign` | cari orang aktif di organisasi yang sama (maks 20) |
| `POST /api/assets/{id}/check-out` | `assets.assign` | `{holderUserId, condition?, note?, dueDate?, version}` |
| `POST /api/assets/{id}/check-in` | `assets.assign` | `{condition?, note?, version}` |
| `POST /api/assets/{id}/status` | `assets.update` | `{to, reason?, version}` |
| `GET /api/assets/{id}/next-statuses` | `assets.read` | pilihan yang ditawarkan UI (server yang memutuskan) |
| `GET /api/assets/{id}/assignments` | `assets.read` | riwayat kustodian |
| `GET /api/me/assets` | login | aset yang sedang dipegang pemanggil; tidak memuat biaya |

Semua mutasi memakai `version` (409 bila usang). Kesalahan: 422 validasi, 409 konflik/transisi tak sah, 404 bukan di organisasi ini.

## 4. Permission
`assets.assign` baru: `asset_manager` dan `asset_custodian`. Daftar orang (`holders`) hanya untuk yang boleh menyerahkan, supaya direktori pengguna tidak terbuka bagi semua pemegang `assets.read`.

## 5. Tes wajib
Siklus serah-terima penuh (status, pemegang, riwayat, timeline, audit); pengembalian rusak → perawatan; aturan (satu pemegang, orang aktif, versi, tanggal); 5 check-out paralel → tepat satu berhasil; izin; edit asset yang dipegang; tabel transisi + alasan; hilang saat dipegang menutup kustodian; isolasi tenant.

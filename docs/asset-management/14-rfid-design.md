# Rancangan RFID untuk aset

Status: **tahap 0 sudah dibangun (2026-11-10); tahap 1–3 masih usulan dan menunggu pilot perangkat keras.** Ditulis 2026-11-10 setelah membaca kode yang ada (entitas aset, alur hitung stocktake, API key dan webhook, antrean offline, pembersihan data lama). Bagian yang tidak bisa saya pastikan dari kode atau dari perangkat nyata ditandai **[periksa]** dan dikumpulkan di §13. Keputusan produk AD-05 ([04-decisions.md](04-decisions.md)) menunda RFID ke tahap berikutnya; dokumen ini adalah rancangan untuk tahap itu.

## 1. Tujuan dan batas

**Tujuan.** Mempercepat pendataan aset, stock opname, serah terima, dan pemantauan perpindahan dengan membaca tag RFID, tanpa melemahkan kontrol yang sudah menjadi keunggulan produk (bulan tertutup, pemisahan tugas, jejak audit tak dapat diubah).

**Yang tidak dijanjikan:**
- **Bukan GPS dan bukan pelacakan kontinu.** Yang bisa diberikan RFID adalah "terakhir terlihat di pembaca X pada waktu T".
- **Bukan bukti keaslian.** EPC bisa dikloning; pembacaan adalah petunjuk, bukan keputusan.
- **Bukan pelacakan orang.** Aset yang dipegang orang tidak boleh berubah menjadi riwayat posisi orang itu (§8).
- **Bukan syarat.** Aplikasi tetap lengkap dan benar tanpa RFID; QR, scanner USB, dan input manual tetap bekerja.

## 2. Apa yang sudah ada (dasar rancangan)

| Kemampuan sekarang | Letaknya di kode | Dipakai RFID untuk |
|---|---|---|
| Satu nomor tag unik per aset per tenant, tidak pernah berubah | `Asset.Tag` | tag RFID menunjuk ke aset yang sama; tidak ada identitas ganda |
| Hitung stocktake: daftar dibekukan, hasil Found/Damaged, lokasi ditemukan, aset tak terduga, pindaian ulang dari ponsel offline tidak menimpa hitungan yang lebih baru | `StocktakeService.CountAsync`, `CountRequest.CountedAt`, `src/lib/offline-queue.ts` | endpoint hitung massal memakai aturan yang sama |
| Pengambilan tag dari teks mentah atau dari URL QR (`…/a/{tag}`) | `StocktakeService.ExtractTag` | titik tambah untuk EPC |
| Lokasi resmi aset (`LocationId`) hanya berubah lewat Transfer, edit, atau koreksi stocktake; koreksi tercatat sebagai peristiwa `location_corrected` | `AssetService`, `AssetCustodyService`, `StocktakeService` | RFID **tidak** mengubah lokasi resmi; ia menambah lokasi "terakhir terlihat" |
| Riwayat peristiwa aset, tak dapat diubah | `AssetEvent` | peringatan RFID dicatat di sini |
| API key (hash, scope, kedaluwarsa, cabut) dan jalur `/api/integration/v1` dengan Bearer, batas laju, tenant dari kunci | `ApiKey`, `IntegrationEndpoints`, `IntegrationCatalog` | kredensial tiap pembaca |
| Webhook bertanda tangan dengan katalog peristiwa | `WebhookEndpoint`, `IntegrationCatalog.Events` | peringatan keluar ke sistem lain |
| Rahasia terenkripsi AES-GCM, pembatas laju di PostgreSQL, pekerja retensi | `ISecretProtector`, `PostgresRateLimiter`, `RetentionWorker` | pengamanan dan pembersihan data baca |

**Yang belum ada:** kolom atau tabel identitas RFID, pembaca dan zona, penyimpanan pembacaan, pencarian aset lewat EPC, hitung massal, dan scope tulis di API integrasi (sekarang semua scope baca-saja, `assets:read`, `costs:read`, `finance:read`).

## 3. Prinsip

| # | Prinsip | Artinya |
|---|---|---|
| R1 | **RFID melengkapi QR, tidak menggantikan** | Aset boleh punya QR saja, RFID saja, atau keduanya; semuanya menunjuk ke satu aset. |
| R2 | **Pembacaan adalah observasi, bukan perintah** | Satu pembacaan tidak pernah mengubah status, pemegang, lokasi resmi, atau keuangan. Ia hanya mengisi "terakhir terlihat" dan, bila aturan terpenuhi, membuat peringatan. |
| R3 | **Tahan duplikat, urutan terbalik, dan offline** | Pembaca mengirim ulang, mengirim dobel, dan mengirim terlambat. Semua endpoint idempoten. |
| R4 | **Kredensial per pembaca, bisa dicabut** | Satu kunci per pembaca atau perangkat; kunci pembaca tidak bisa membaca data aset. |
| R5 | **Mati secara default, dinyalakan per tenant** | Selaras dengan rancangan AI ([13-ai-design.md](13-ai-design.md)): tenant memutuskan. |
| R6 | **Privasi orang lebih penting daripada kelengkapan data** | Lihat §8. |
| R7 | **Pembacaan bukan bukti** | Tidak ada persetujuan, pelepasan, atau penutupan yang bergantung pada pembacaan saja. |

## 4. Model data (migrasi tambahan saja)

Semua tabel `ITenantScoped`. Tidak ada tabel lama yang diubah.

**`asset_identifiers`** — satu aset boleh punya banyak tag (tag rusak diganti):

| Kolom | Catatan |
|---|---|
| `tenant_id`, `id` | |
| `asset_id` | |
| `kind` | `rfid_epc` (nanti bisa `nfc`, `barcode_alt`) |
| `value` | EPC dalam heksadesimal huruf besar, tanpa spasi |
| `status` | `active` \| `lost` \| `retired`; hanya satu `active` per aset per `kind` |
| `created_at`, `created_by`, `retired_at`, `retired_by` | |

Unik `(tenant_id, kind, value)`. EPC yang sama boleh ada di dua tenant, tidak boleh dua kali di satu tenant. Tag yang sudah `retired` tidak dipakai lagi untuk aset lain (mencegah tag bekas menunjuk aset baru).

**`rfid_readers`**:

`tenant_id, id, name, kind (handheld | portal | zone), location_id (zona atau lokasi yang dicakup), direction (none | in | out, untuk pintu), api_key_id, active, min_rssi null, min_reads (default 1), last_seen_at`.

**`rfid_reads`** (hanya-tambah; volume tinggi):

`id bigserial, tenant_id, reader_id, epc, read_at, received_at, batch_id, antenna null, rssi null, asset_id null`. `asset_id` diisi saat diterima bila EPC dikenal; EPC tak dikenal tetap disimpan (untuk daftar "tag belum terdaftar"). Pembersihan oleh `RetentionWorker` setelah N hari (default 30, bisa diatur tenant antara 7 dan 365).

**`asset_sightings`** (keadaan terkini, satu baris per aset):

`asset_id PK, tenant_id, last_seen_at, reader_id, location_id, direction`. Diperbarui dengan upsert dari pembacaan yang lolos ambang; hanya bergerak maju (pembacaan lebih lama dari `last_seen_at` tidak menimpa).

Peristiwa baru di riwayat aset dan katalog webhook: `asset.exit_unrecorded` (aset keluar lewat pintu tanpa transfer atau check-out aktif) dan `asset.not_seen` (tidak terlihat dalam N hari). Peristiwa biasa tidak dibuat per pembacaan, supaya riwayat tidak banjir.

## 5. Alur dan API

### 5.1 Pasangan tag dan aset (pendataan)

Dua cara, dipilih per tenant:

1. **Pairing.** Di detail aset: **Pasang tag RFID** → baca tag dengan pembaca genggam yang bekerja sebagai papan ketik (EPC masuk ke kotak) → tersimpan di `asset_identifiers`. Untuk penerimaan barang banyak: impor CSV `tag,epc` lewat langkah "periksa dulu" yang sudah dipakai impor aset.
2. **Konvensi EPC = tag aset.** Tag RFID ditulis dengan nomor tag aset (dikodekan dalam EPC) oleh printer/encoder RFID, sehingga tidak perlu pairing. Lebih sedikit langkah, tetapi butuh encoder dan EPC yang konsisten. **[periksa: skema pengodean yang muat dan didukung perangkat]**

Pencarian aset lewat EPC ditambahkan di tempat yang sekarang menerima tag: kotak pindai stocktake, kotak pindai serah terima, dan `/a/{tag}`.

### 5.2 Hitung massal (stock opname)

`POST /api/stocktakes/{id}/count-batch` — sesi biasa, izin `stocktake.count`.

```json
{ "reads": [ { "epc": "E2801160600002…", "at": "2026-11-10T08:12:30Z" }, … ],
  "locationId": "…", "source": "rfid-handheld" }
```

Aturan sama dengan `CountAsync` untuk setiap EPC: aset harus dikenal, hasil `Found` (atau `FoundElsewhere` bila lokasi berbeda), aset di luar daftar menjadi "tak terduga", pembacaan lebih lama tidak menimpa hitungan yang lebih baru, daftar yang dibekukan tidak berubah. Balasan memberi ringkasan: diterima, sudah terhitung, tak terduga, EPC tak dikenal (dengan daftarnya). Batas 500 EPC per permintaan pada tahap 0 (tiap kode dihitung dengan aturan satu pindaian, jadi satu permintaan besar lambat; dinaikkan bila ukuran dari pilot mendukung). Di UI: **Baca massal** (tempel hasil, unggah berkas ekspor pembaca, atau mode papan ketik berkelanjutan dengan penghitung langsung). Antrean offline yang sudah ada dipakai ulang untuk mode papan ketik.

### 5.3 Pembaca tetap dan pembacaan lanjut

`POST /api/integration/v1/rfid/reads` — `Authorization: Bearer aak_…` dengan scope baru **`rfid:write`**.

```json
{ "batchId": "7f3a…", "reads": [ { "epc": "E280…", "at": "2026-11-10T08:12:30Z", "antenna": 2, "rssi": -58 } ] }
```

- Kunci terikat ke **satu pembaca** (kolom `api_key_id` di `rfid_readers`); lokasi dan arah berasal dari pembaca, bukan dari isi permintaan.
- Scope `rfid:write` hanya mengizinkan jalur ini: **tidak bisa membaca aset**. Sebaliknya kunci baca-saja tidak bisa mengirim pembacaan. Ini jalur tulis pertama di `/api/integration/v1`, jadi pernyataan "baca-saja" di [10-integration-api.md](10-integration-api.md) harus diperbarui.
- **Idempoten:** `batchId` yang sama diterima ulang tanpa efek; pembacaan ganda dalam jendela 60 detik untuk pasangan (pembaca, EPC) digabung.
- **Batas:** 1.000 pembacaan per permintaan, 600 permintaan per menit per kunci, `at` tidak boleh di masa depan lebih dari 5 menit atau lebih lama dari 7 hari.
- Balasan: `{ accepted, duplicate, unknown, rejected }`. EPC tak dikenal bukan galat.
- **Ambang "terlihat":** pembacaan hanya memperbarui `asset_sightings` bila RSSI ≥ `min_rssi` dan terbaca setidaknya `min_reads` kali dalam jendela singkat, untuk mengurangi pembacaan silang dari ruangan sebelah.

### 5.4 Peringatan

Pada pembaca `kind = portal` dengan `direction = out`: bila aset terbaca keluar dan **tidak ada** check-out atau transfer aktif (dan bukan sedang dalam pemeliharaan di luar tempat), buat peristiwa `asset.exit_unrecorded`, tampilkan di dasbor, kirim webhook dan email ke pemegang izin `rfid.manage`/Asset Manager. **Tidak ada tindakan otomatis** pada aset (R2).

Pekerjaan terjadwal (pola `MaintenanceScheduler`) menandai aset aktif yang belum terlihat dalam N hari di zona yang seharusnya memiliki pembaca: `asset.not_seen`. Hanya untuk aset yang punya tag RFID aktif.

## 6. Tampilan

- **Detail aset:** tab Overview menampilkan "Terakhir terlihat di {zona} · {waktu}" bila ada; tombol Pasang/Ganti tag RFID; di Custody, "Pindai untuk memastikan" saat check-out/in.
- **Register:** filter **Terlihat** (semua, tidak terlihat >N hari, di luar lokasi resmi) dan kolom opsional "Terakhir terlihat". Filter dan URL memakai pola yang baru ada di Register.
- **Stocktake:** tombol **Baca massal**; penghitung "N terbaca, M belum".
- **Dasbor:** satu blok "Perlu perhatian dari RFID" (keluar tanpa catatan, tidak terlihat), bukan grafik tersendiri.
- **Administrasi → RFID:** pembaca (nama, jenis, lokasi, arah, kunci, status, terakhir terlihat), tag belum terdaftar, pengaturan retensi dan ambang.
- Teks baru masuk ke kamus Indonesia.

## 7. Izin dan audit

**Tahap 0 memakai izin yang sudah ada:** `assets.read` (melihat tag), `assets.update` (memasang, mengganti, menonaktifkan), `assets.import` (impor daftar), `stocktake.count` (hitung massal). Izin `rfid.*` di bawah baru dibuat bersama "terakhir terlihat" di tahap 1, karena sebelum itu belum ada data lokasi yang perlu dibatasi.

Izin baru di `Permissions.cs` (tahap 1):
- `rfid.read` — melihat "terakhir terlihat" dan peringatan.
- `rfid.manage` — mengelola pembaca, kunci, pairing, pengaturan.

Pemetaan awal: `rfid.manage` Admin dan Asset Manager; `rfid.read` Asset Manager, Asset Custodian, Finance Controller. User biasa tidak. Perlu ditambahkan ke [../09-rbac-matrix.md](../09-rbac-matrix.md) dan seeder peran **[periksa: cara peran bawaan diperbarui untuk tenant yang sudah ada]**.

Audit (`AuditWriter`): `rfid.reader.created|updated|revoked`, `rfid.tag.paired|retired`, `rfid.settings.updated`, `rfid.count_batch` (jumlah, bukan isi). Pembacaan biasa **tidak** masuk audit; ia punya tabel sendiri dengan retensi.

## 8. Privasi dan keamanan

| Risiko | Penangkal |
|---|---|
| **Melacak orang lewat asetnya** (laptop di tas) | `asset_sightings` hanya tampil untuk `rfid.read`; aset yang sedang dipegang seseorang tidak menampilkan "terlihat di" kepada selain pengelola aset; tidak ada tampilan "riwayat posisi per orang"; retensi pembacaan dibatasi; dokumen kebijakan tenant sebelum dinyalakan. Ini bukan nasihat hukum; kepatuhan terhadap UU PDP (UU 27/2022) perlu ditinjau tenant. |
| **EPC dikloning atau dipalsukan** | R2 dan R7: pembacaan tidak mengubah apa pun yang penting dan tidak menyetujui apa pun; peringatan memerlukan pemeriksaan manusia. |
| **Pembaca palsu atau kunci bocor** | Satu kunci per pembaca (cabut tanpa mengganggu yang lain); kunci hanya bisa menulis pembacaan; daftar putih IP pembaca opsional; pembaca baru tidak aktif sampai admin mengaktifkannya. |
| **Pengulangan paket lama** | Batas usia `at`, `batchId` idempoten. |
| **Banjir pembacaan** | Batas per kunci lewat `IRateLimiter`, batas ukuran paket, penggabungan duplikat. |
| **Pembacaan silang antar ruangan** | `min_rssi`, `min_reads`, kalibrasi zona saat pemasangan. |
| **Data bertumpuk** | Retensi terjadwal; indeks `(tenant_id, epc, read_at)`; sighting disimpan terpisah dari pembacaan mentah. |
| **Isolasi tenant** | Tenant diambil dari kunci pembaca; EPC unik per tenant; tidak ada pencarian EPC lintas tenant. |
| **Pembacaan menjadi sumber kebenaran lokasi** | Lokasi resmi hanya berubah lewat alur yang ada (Transfer, edit, koreksi stocktake). |

## 9. Perangkat dan integrasi

Rancangan ini sengaja tidak terikat satu merek. **Belum diverifikasi dengan perangkat apa pun.**

| Jenis perangkat | Cara terhubung | Catatan |
|---|---|---|
| **Pembaca genggam, mode papan ketik** | Mengetik EPC ke kotak pindai | Paling sederhana; tersedia sejak tahap 0; satu pembacaan per ketukan, jadi hitung massal memakai ekspor berkas atau mode papan ketik berkelanjutan |
| **Pembaca genggam Android dengan SDK vendor** | Aplikasi vendor mengekspor atau mengunggah; aplikasi pendamping asli di luar cakupan awal | PWA tidak bisa memakai SDK pembaca langsung |
| **Pembaca tetap (pintu/zona)** | Biasanya protokol vendor (misalnya LLRP) atau dorongan MQTT/HTTP | Kita tidak berbicara LLRP; dibutuhkan **gateway tepi** kecil di lokasi yang mengubah pembacaan menjadi permintaan HTTPS ke §5.3. Skrip/kontainer rujukan disediakan; **[periksa: protokol dan keluaran pembaca yang dipilih]** |

**Tag.** UHF EPC Gen2 (ISO 18000-63) adalah pilihan umum untuk aset. Tag label biasa kurang andal di logam dan cairan; mesin, kendaraan, dan rak logam butuh tag khusus logam. Pita frekuensi UHF dan izin perangkat di Indonesia perlu dicek **[periksa: regulasi dan sertifikasi perangkat sebelum membeli]**.

## 10. Pengujian

Tes memakai pembaca tiruan (`FakeReader`) yang mengirim permintaan ke API; tidak butuh perangkat keras.

**Unit dan integrasi (xUnit, PostgreSQL asli):**
- Identitas: EPC unik per tenant; EPC sama di dua tenant diperbolehkan; satu `active` per aset; tag `retired` tidak bisa dipakai ulang; pencarian EPC tak dikenal tidak bocor lintas tenant.
- Ingest: `batchId` idempoten; duplikat dalam 60 detik digabung; EPC tak dikenal dihitung, bukan galat; `at` di masa depan atau terlalu lama ditolak; ambang `min_rssi` dan `min_reads` diberlakukan; paket di atas batas ditolak.
- Kredensial: kunci `rfid:write` tidak bisa membaca `/assets`; kunci `assets:read` tidak bisa mengirim pembacaan; kunci yang dicabut atau kedaluwarsa ditolak; kunci pembaca A tidak bisa menulis atas nama pembaca B.
- **R2 (invarian utama):** setelah ribuan pembacaan, status, pemegang, `LocationId`, dan data keuangan aset tidak berubah.
- Peringatan: `asset.exit_unrecorded` hanya bila tidak ada check-out/transfer aktif; tidak dibuat dua kali untuk satu keluaran; `asset.not_seen` hanya untuk aset ber-tag aktif.
- Hitung massal setara dengan hitung satu per satu untuk daftar yang sama; EPC di luar daftar menjadi "tak terduga"; pembacaan lebih lama tidak menimpa yang lebih baru.
- Izin: tanpa `rfid.read`, "terakhir terlihat" tidak ada di respons; aset yang sedang dipegang menyembunyikannya bagi non-pengelola.
- Retensi: pembacaan lama dibersihkan, sighting tetap.

**Beban:** 1.000 pembacaan per paket, 50 paket paralel, tanpa galat server (ambang ditetapkan setelah ukuran pertama).

**Pilot perangkat keras (tidak bisa digantikan tes):** satu pembaca genggam dan satu pintu di satu lokasi, 200–500 aset bertag. Metrik: persentase aset yang terbaca pada hitung massal dibanding hitung manual, waktu stock opname dibanding sebelumnya, jumlah peringatan salah per hari di pintu. **Ambang penerimaan belum ditetapkan**; tetapkan setelah angka pilot pertama.

## 11. Tahapan

Ukuran relatif kasar (S/M/L), bukan janji waktu.

| Tahap | Isi | Ukuran | Butuh perangkat keras |
|---|---|---|---|
| 0 | `asset_identifiers`, pairing (manual dan impor CSV), pencarian EPC di kotak pindai, endpoint dan UI **hitung massal** | M | pembaca genggam apa pun yang bisa mengekspor atau berfungsi sebagai papan ketik |
| 1 | Pembaca dan zona, API `rfid/reads` dengan scope `rfid:write`, `asset_sightings`, "terakhir terlihat", filter "tidak terlihat", retensi | L | satu pembaca tetap atau gateway |
| 2 | Pembaca pintu, `asset.exit_unrecorded` dan `asset.not_seen`, dasbor, webhook, gateway tepi rujukan | L | pembaca pintu |
| 3 | Usulan hitung dari pembaca zona ("terlihat 24 jam terakhir"), pemastian pindai saat serah terima | M | — |

Urutan yang disarankan: **tahap 0 → pilot kecil → tahap 1 → keputusan lanjut**. Tahap 0 sudah memberi manfaat terbesar (stock opname cepat) dengan risiko terkecil, dan hasil pilotnya menentukan apakah tahap 2 layak.

## 12. Dokumen yang perlu diperbarui jika disetujui

- [04-decisions.md](04-decisions.md): AD-05 menjadi "RFID masuk, bertahap".
- [01-prd.md](01-prd.md): pindahkan RFID dari "di luar cakupan" ke cakupan.
- [10-integration-api.md](10-integration-api.md): scope `rfid:write` sebagai jalur tulis pertama.
- [12-demo-and-positioning.md](12-demo-and-positioning.md): hapus "Tidak ada: RFID" setelah tahap 0 selesai, dan jangan mengklaim pelacakan waktu nyata.

## 12a. Yang sudah dibangun (tahap 0)

- **Data:** tabel `asset_identifiers` (migrasi `RfidIdentifiers`, hanya menambah tabel); kode unik per tenant selamanya, satu aktif per aset (ditegakkan di kode; indeks unik sebagian sengaja tidak dipakai karena urutan perintah EF tidak terjamin saat mengganti tag), tag yang dinonaktifkan tidak dipakai ulang.
- **API:** `GET/POST /api/assets/{id}/identifiers`, `POST …/identifiers/{id}/retire`, `POST /api/assets/identifiers/import` (periksa dulu, simpan hanya bila semua baris benar), `POST /api/stocktakes/{id}/count-batch`; kode tag juga diterima di `POST …/count` dan pencarian Register (`q`).
- **Tampilan:** panel "Tag RFID" di detail aset (pasang, ganti, nonaktifkan, riwayat tag), tombol "Impor tag RFID" di Register, panel "Baca banyak tag" di stocktake, dua peristiwa baru di riwayat aset.
- **Tes:** 7 tes .NET (`AssetIdentifierTests`: normalisasi, satu kali pakai, isolasi tenant, impor, pencarian, hitung massal dan invarian "membaca tidak mengubah aset", batas) dan 2 tes Playwright (`rfid.spec.ts`).
- **Tidak dibangun (menunggu pilot):** pembaca dan zona, API `rfid/reads`, "terakhir terlihat", peringatan pintu, izin `rfid.*`, gateway tepi, usulan hitung dari pembaca zona.
- **Tidak diuji dengan perangkat nyata.** Semua pengujian memakai kode yang diketik atau disalin; apakah pembaca genggam tertentu bekerja di kotak pindai belum diketahui.

## 13. Keputusan terbuka dan hal yang belum diverifikasi

**Perlu keputusan Anda:**
1. **Perangkat:** merek dan model pembaca genggam dan pembaca tetap yang akan dipakai (atau masih dicari), dan jenis tag.
2. **Prioritas:** stock opname dulu (tahap 0), atau pelacakan pintu juga masuk pilot.
3. **Pendataan tag:** pairing, atau konvensi EPC = tag aset dengan encoder.
4. **Lokasi pilot:** satu gudang atau kantor, jumlah aset bertag.
5. **Kebijakan privasi:** aset yang dibawa orang (laptop) ikut diberi tag atau tidak, dan siapa yang boleh melihat "terakhir terlihat".
6. **Retensi bawaan** pembacaan mentah (usul 30 hari).

**Belum saya verifikasi (jangan diperlakukan sebagai fakta):**
- Perilaku dan keluaran pembaca apa pun, termasuk apakah mode papan ketik cocok dengan kotak pindai stocktake yang ada.
- Protokol pembaca tetap yang akan dipilih dan apakah gateway tepi cukup.
- Pita frekuensi dan izin perangkat RFID di Indonesia.
- Keandalan baca pada aset logam dan cairan di lokasi sebenarnya.
- Cara peran bawaan diperbarui untuk tenant yang sudah ada **[periksa]**.
- Skema pengodean EPC dari nomor tag aset **[periksa]**.
- Biaya tag dan perangkat keras.

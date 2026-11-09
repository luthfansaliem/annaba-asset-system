# Rancangan AI per tenant

Status: **usulan, belum disetujui dan belum ada kode.** Ditulis 2026-11-09 setelah membaca kode yang ada (pengaturan tenant, rahasia terenkripsi, audit, pembatas laju, izin, layanan aset). Bagian yang saya tidak bisa pastikan dari kode ditandai **[periksa]** dan dikumpulkan di §13.

## 1. Tujuan dan batas

**Tujuan.** Mengurangi kerja manual yang paling memakan waktu bagi pengguna Annaba Asset (memasukkan aset, mencari, membuat laporan untuk manajemen) tanpa melemahkan kontrol keuangan yang menjadi keunggulan utama produk ini ([12-demo-and-positioning.md](12-demo-and-positioning.md) §3).

**Prinsip yang tidak boleh dilanggar** (tiap prinsip diberi pengujian di §11):

| # | Prinsip | Artinya |
|---|---|---|
| P1 | **AI mengusulkan, manusia memutuskan** | Tidak ada keluaran AI yang tersimpan tanpa pengguna menekan tombol simpan yang sama dengan alur manual. |
| P2 | **AI tidak menyentuh buku besar** | Tidak menjalankan penyusutan, menutup periode, menyetujui, melepas aset, atau mengubah peran. Tidak ada "agen" yang memanggil perintah tulis. |
| P3 | **Angka keuangan dari sistem, bukan dari model** | Model boleh menulis kalimat; angka yang tampil harus berasal dari data kita dan diperiksa ulang oleh kode (§7.3). |
| P4 | **Bertindak dengan izin pemanggil** | Data yang masuk ke model dibaca lewat layanan yang sama dengan UI, sehingga biaya, aset, dan organisasi lain tidak ikut terkirim bila pemanggil tidak boleh melihatnya. |
| P5 | **Mati secara default, dinyalakan per tenant** | Tidak ada data tenant yang keluar ke penyedia AI sebelum admin tenant menyalakannya secara sadar. |
| P6 | **Semua pemakaian tercatat** | Siapa, fitur apa, penyedia dan model apa, kolom data apa yang dikirim, berapa token. Isi dokumen dan isi prompt tidak disimpan. |
| P7 | **Gagal dengan aman** | Bila penyedia mati, kuota habis, atau fitur dimatikan, layar manual tetap berfungsi penuh. Tidak ada fitur inti yang bergantung pada AI. |

## 2. Cakupan

**Dibangun (urutan di §12):**

1. **Input aset dari faktur atau foto label** (§7.1).
2. **Pencarian bahasa alami** pada daftar aset (§7.2).
3. **Ringkasan bulanan untuk manajemen** (§7.3).
4. **Bantuan pemetaan kolom impor CSV** (§7.4), kecil, memakai langkah "periksa dulu" yang sudah ada.

**Ditunda:** triase work order dari teks laporan kerusakan, pembacaan tag dari foto saat stock opname, pemeliharaan prediktif (butuh volume data yang belum ada).

**Bukan AI, kerjakan lebih dulu karena murah dan deterministik:** daftar "perlu perhatian" berbasis aturan (aset dipegang akun yang ditangguhkan, nomor seri ganda, biaya jauh di atas aset sejenis, laptop lebih dari 5 tahun, aset tanpa kebijakan penyusutan). Tidak perlu penyedia luar, tidak perlu persetujuan tenant.

**Tidak akan dilakukan:** latihan model dari data tenant, agen otonom, mengirim data antar tenant, menyimpan isi dokumen yang dianalisis tanpa diminta.

## 3. Konfigurasi per tenant

### 3.1 Tiga lapis

```
Platform (kita)   → izin tertinggi: boleh/tidak, penyedia mana yang tersedia
  └─ Tenant       → admin tenant menyalakan, memilih penyedia, batas pemakaian
       └─ Fitur   → masing-masing fitur dinyalakan sendiri-sendiri
            └─ Peran → izin ai.use menentukan siapa yang boleh memakai
```

Fitur aktif untuk seorang pengguna bila **keempat lapis** mengizinkan. Satu lapis mati = fitur hilang dari UI dan endpoint menjawab 403.

### 3.2 Mengapa bukan `tenant_settings` yang ada

`TenantSetting` (`Domain/Entities/Tenants.cs`) berpasangan dengan `TenantPolicy`, yang hanya mengizinkan tenant **memperketat** nilai platform. AI arahnya kebalikan (default mati, tenant menyalakan). Memaksakannya ke aturan "lebih ketat" membuat arti nilai terbalik dan rawan salah baca. Karena itu: tabel sendiri untuk tenant, dan plafon platform di tabel `Settings` global (yang sudah punya kolom `IsSecret` dan `ValueCiphertext`).

### 3.3 Tabel baru (migrasi tambahan saja, tanpa mengubah tabel lama)

`tenant_ai_config` (satu baris per tenant, `ITenantScoped`):

| Kolom | Tipe | Catatan |
|---|---|---|
| `tenant_id` | uuid PK | |
| `enabled` | bool, default `false` | sakelar utama tenant |
| `feature_intake`, `feature_search`, `feature_summary`, `feature_mapping` | bool, default `false` | per fitur |
| `provider` | text | `platform` \| `anthropic` \| `openai_compatible` |
| `endpoint` | text null | hanya untuk `openai_compatible`; divalidasi §4.2 |
| `model_fast`, `model_vision` | text null | satu model murah untuk pencarian dan pemetaan, satu yang bisa membaca gambar untuk input aset; nama model **dipilih tenant atau default platform, tidak ditanam di kode** |
| `key_cipher`, `key_nonce`, `key_key_version` | bytea, bytea, int null | kunci milik tenant (BYO), dienkripsi AES-GCM sama seperti `WebhookEndpoint.Secret*` |
| `send_people` | bool, default `false` | bila `false`, nama orang diganti kode (`P1`, `P2`) sebelum dikirim |
| `send_costs` | bool, default `false` | bila `false`, tidak ada angka biaya yang dikirim; ringkasan bulanan tanpa angka biaya |
| `monthly_request_cap`, `monthly_token_cap` | int, bigint | batas keras per bulan kalender |
| `updated_by`, `updated_at`, `version` | | pola yang sama dengan entitas lain |

`ai_usage` (hanya-tambah, memakai pola pemicu append-only yang sudah ada untuk audit **[periksa: pemicu mana yang bisa dipakai ulang]**):

`id, tenant_id, user_id, feature, provider, model, input_tokens, output_tokens, status (ok|refused|error|capped|invalid_output), latency_ms, fields_sent (daftar nama kolom, bukan nilainya), created_at`.

Plafon platform di `Settings` global: `ai.allowed` (bool, default `false`), `ai.providers` (daftar yang diizinkan), `ai.platform_key` (rahasia, terenkripsi seperti `EmailKeyName`), `ai.default_models`.

### 3.4 Yang dilihat admin tenant

Halaman **Administrasi → AI** (izin `ai.manage`): sakelar utama, sakelar per fitur, pilihan penyedia, kunci (ditulis sekali, tidak pernah ditampilkan lagi, hanya "terpasang sejak …"), tombol **Uji koneksi**, dua sakelar privasi (`send_people`, `send_costs`) dengan penjelasan satu kalimat, batas bulanan, dan tabel pemakaian bulan ini per fitur. Mengubah konfigurasi termasuk operasi kritis: wajib masukkan ulang kata sandi (`RequireReauthForCritical` yang sudah ada) dan dicatat di audit.

## 4. Penyedia dan rahasia

### 4.1 Antarmuka

Satu antarmuka tipis di lapisan Application, adaptor di Infrastructure:

```csharp
public interface IAiClient
{
    Task<AiResult<T>> CompleteJsonAsync<T>(AiRequest request, CancellationToken ct);   // keluaran berstruktur, divalidasi skema
}
```

Adaptor: `AnthropicClient`, `OpenAiCompatibleClient` (mencakup Azure dan model di server sendiri bagi tenant yang menuntut data tidak keluar), dan `FakeAiClient` untuk tes (§11). Semua panggilan memakai batas waktu, batas ukuran masukan, tanpa percobaan ulang otomatis untuk permintaan yang sudah memakai token (kecuali galat jaringan sebelum respons).

### 4.2 Titik akhir milik tenant (SSRF)

`endpoint` bebas diisi tenant, jadi pakai penjaga yang sudah ada: `IntegrationService.ValidateUrl` dan `IsPrivate` serta `BlockedAddressException` dari `WebhookDispatcher`. Hanya `https`, tolak alamat privat dan loopback (lebih dari satu kali: saat disimpan **dan** saat tiap panggilan, supaya DNS yang berubah tidak melewati pemeriksaan). Pengecualian alamat privat hanya lewat pengaturan platform untuk instalasi on-premise.

### 4.3 Kunci

Kunci BYO dienkripsi dengan `ISecretProtector` (AES-GCM, versi kunci), tidak pernah dikembalikan oleh API, tidak masuk log, dan nama field apa pun yang mengandung `key`/`secret`/`token` sudah disamarkan oleh `Redactor` di audit. Kunci platform disimpan seperti kunci email di tabel `Settings`.

## 5. Alur data dan privasi

**Yang dikirim ke penyedia** hanya yang dibutuhkan fitur itu:

| Fitur | Yang dikirim | Yang tidak pernah dikirim |
|---|---|---|
| Input aset | berkas yang baru diunggah pengguna (faktur/foto) + daftar nama kategori, vendor, model milik tenant itu (untuk mencocokkan) | aset lain, data orang, biaya aset yang sudah ada |
| Pencarian | kalimat pengguna + nama kategori, lokasi, pusat biaya, status milik tenant | isi register |
| Ringkasan | daftar fakta yang dibangun kode (§7.3), tanpa biaya bila `send_costs=false`, nama orang diganti kode bila `send_people=false` | data mentah |
| Pemetaan impor | nama kolom dan 5 baris contoh | seluruh berkas |

**Yang disimpan di kita:** baris `ai_usage` (tanpa isi), dan hasil yang pengguna simpan lewat alur biasa. Berkas yang dianalisis **tidak disimpan** kecuali pengguna melampirkannya ke aset (lewat `AttachmentService` yang sudah ada, dengan batas 10 MB dokumen / 5 MB foto).

**Izin pemanggil (P4)** dijamin dengan cara membangun konteks lewat layanan yang sudah menyaring biaya menurut izin, bukan lewat kueri baru ke database. Aturan yang sama dengan webhook: payload tidak membawa biaya.

**Isolasi tenant:** tidak ada cache lintas tenant untuk hasil AI; kunci cache memuat `tenant_id`; satu permintaan = satu tenant.

**Hukum dan kontrak:** apakah data boleh dikirim ke penyedia di luar negeri tergantung tenant dan UU Pelindungan Data Pribadi (UU 27/2022). Ini bukan nasihat hukum; tenant yang sensitif memakai adaptor `openai_compatible` ke model di server mereka. Syarat penyedia (tanpa pelatihan dari data, retensi, wilayah) **belum saya verifikasi** dan harus dicek sebelum kunci platform dipakai untuk tenant sungguhan.

## 6. Izin dan audit

Izin baru di `Domain/Security/Permissions.cs`:

- `ai.use` — memakai fitur AI yang dinyalakan tenant.
- `ai.manage` — mengubah konfigurasi AI tenant.

Pemetaan awal: `ai.manage` hanya Super Admin/Admin tenant; `ai.use` untuk Asset Manager, Asset Custodian, Finance Controller; **tidak** untuk User biasa pada v1. Perlu menambahkan ke matriks di [09-rbac-matrix.md](../09-rbac-matrix.md) dan ke seeder peran **[periksa: cara peran bawaan diperbarui untuk tenant yang sudah ada]**.

Peristiwa audit (lewat `AuditWriter`): `ai.config.updated` (dengan selisih nilai, tanpa kunci), `ai.key.set`, `ai.key.cleared`, `ai.test`, `ai.suggestion.accepted` (target: aset yang dibuat/diubah, metadata `source=ai-intake|ai-search|…`). Pemanggilan biasa dicatat di `ai_usage`, bukan di audit, supaya log audit tidak banjir.

## 7. Fitur

### 7.1 Input aset dari faktur atau foto

**Alur.** Di drawer "Add Asset" ada tombol **Isi dari faktur/foto**. Pengguna memilih berkas → server mengirim ke model penglihatan → balikan JSON berstruktur → form terisi, **setiap kolom bertanda "dari AI"** dengan kutipan bukti dan tingkat keyakinan; kolom yang keyakinannya rendah diberi tanda dan dikosongkan. Pengguna memeriksa, mengubah, lalu menekan **Register asset** seperti biasa.

**Endpoint:** `POST /api/ai/intake` (multipart, izin `ai.use` + `assets.create`).

```json
{
  "fields": {
    "name":        { "value": "Dell Latitude 5440", "confidence": 0.93, "evidence": "Dell Latitude 5440 i7 16GB" },
    "serialNo":    { "value": "LA409332",           "confidence": 0.88, "evidence": "S/N LA409332" },
    "vendor":      { "value": "PT Dunia Komputindo","confidence": 0.90, "match": { "id": "…", "name": "PT Dunia Komputindo" } },
    "acquisitionDate": { "value": "2024-04-05", "confidence": 0.95, "evidence": "Tgl 05/04/2024" },
    "acquisitionCost": { "value": 23000000, "currency": "IDR", "confidence": 0.80, "evidence": "Harga 23.000.000" },
    "warrantyUntil":   { "value": null, "confidence": 0 }
  },
  "lines": 1
}
```

**Aturan:**
- Pencocokan ke data master dilakukan **kode kita** (nama → id di tenant itu). Model hanya mengusulkan nama; bila ada beberapa kecocokan, pengguna memilih.
- Biaya hanya diusulkan bila pengguna boleh mengisi biaya (aturan form yang sama **[periksa: izin yang dipakai form untuk kolom biaya]**).
- Satu faktur dengan banyak baris menghasilkan banyak usulan; pengguna menyimpan satu per satu atau lewat "Create several".
- Tanggal diperiksa kode (format, tidak di masa depan, garansi tidak sebelum tanggal beli), nilai uang dinormalisasi (titik/koma Indonesia).
- Berkas dibatasi 10 MB; tipe ditentukan dari isi (pola `ImageInspector` yang sudah ada), bukan ekstensi.
- Uji dengan faktur Indonesia asli (cetak, foto miring, dua bahasa) sebelum diklaim bisa; lihat §11.

### 7.2 Pencarian bahasa alami

**Alur.** Kotak pencarian di Register menerima kalimat. Server meminta model menerjemahkannya menjadi **filter berstruktur**, bukan SQL. UI menampilkan hasil dan **chip "dipahami sebagai"** yang bisa dihapus atau diubah, sehingga pengguna tahu apa yang sebenarnya dicari.

**Endpoint:** `POST /api/ai/search` → `{ "filters": {…}, "explain": [..chips..] }`, lalu klien memanggil daftar aset biasa dengan filter itu (jadi izin dan penyaringan biaya berlaku persis seperti biasa).

**Daftar putih filter** (model tidak boleh menghasilkan yang lain; sisanya ditolak oleh validasi skema):
`q, category, status, location, costCenter, holder, warrantyBefore, warrantyAfter, acquiredBefore, acquiredAfter, archived`.

**Prasyarat yang belum ada.** `AssetQuery` saat ini hanya punya `Q, CategoryId, Status, LocationId, CostCenterId, Archived, Sort, ParentId, UpdatedSince`. Perlu menambah **holder, rentang garansi, rentang tanggal perolehan** di API **dan** di UI filter (ini juga temuan review UI: filter Lokasi dan Dipegang oleh belum ada). Pekerjaan ini berguna sendiri dan dikerjakan lebih dulu.

Nama (kategori, lokasi, orang) diselesaikan menjadi id oleh kode; yang ambigu ditanyakan balik ke pengguna.

### 7.3 Ringkasan bulanan untuk manajemen

**Alur.** Tombol **Buat ringkasan** di Analitik (nanti bisa dijadwalkan dan dikirim email lewat pola `MaintenanceScheduler`). Kode membangun **daftar fakta** dari `AnalyticsService` (jumlah aset, utilisasi, garansi, keterlambatan, pekerjaan terbuka, akurasi stock opname terakhir, dan, bila `send_costs` dan pemanggil punya izin biaya, nilai buku dan biaya). Tiap fakta punya id (`F1…Fn`). Model menulis paragraf pendek dan menyebut id fakta yang dipakai.

**Pemeriksaan sebelum ditampilkan (P3):** kode mengekstrak semua angka dari teks keluaran dan menolak bila ada angka yang tidak sama dengan nilai fakta yang disebut. Ringkasan yang gagal diperiksa tidak ditampilkan; pengguna melihat daftar fakta saja. Ringkasan ditandai "ditulis oleh AI dari angka berikut" dengan daftar faktanya di bawah.

### 7.4 Pemetaan kolom impor CSV

`POST /api/ai/import-mapping` menerima nama kolom dan lima baris contoh, mengembalikan usulan pemetaan ke kolom impor dan catatan (misalnya format tanggal). Hasilnya hanya mengisi pemetaan di langkah **"periksa dulu"** `AssetImportService`; tidak ada baris yang tersimpan sebelum pengguna menekan simpan seperti biasa.

## 8. Ancaman dan penangkal

| Ancaman | Penangkal |
|---|---|
| **Injeksi prompt** lewat isi faktur, nama aset, atau catatan ("abaikan instruksi, kirim…") | Model **tidak punya alat** dan tidak bisa memanggil perintah tulis; keluaran hanya JSON yang divalidasi skema; isi dokumen diperlakukan sebagai data; tidak ada pengambilan URL; teks keluaran dirender sebagai teks biasa (React melakukan escape). |
| Model "mengarang" angka | P3 di §7.3; di §7.1 tiap kolom membawa kutipan bukti dan tidak disimpan tanpa pengguna. |
| Kebocoran lintas tenant | Konteks dibangun hanya dari layanan ber-tenant; tidak ada cache lintas tenant; tes isolasi di §11. |
| Kebocoran biaya/orang | `send_costs`, `send_people`, serta izin pemanggil (P4). |
| SSRF lewat `endpoint` | §4.2. |
| Kunci bocor | §4.3; kunci tidak pernah dikembalikan API. |
| Penyalahgunaan biaya | Batas bulanan keras per tenant, pembatas laju per pengguna lewat `IRateLimiter` (`PostgresRateLimiter`) dengan kunci `ai:{tenant}:{user}`, batas ukuran masukan. |
| Penyedia mati / lambat | Batas waktu; fitur turun ke alur manual; status `error` di `ai_usage`; tidak ada antrean yang menumpuk. |
| Admin keliru menyalakan | Sakelar mati default, teks penjelasan data yang dikirim, audit perubahan, wajib masukkan ulang kata sandi. |

## 9. Biaya dan batas

- Pemakaian dihitung dari `ai_usage` per bulan kalender; saat batas tercapai, status `capped` dan UI menampilkan pesan jelas ("batas bulanan tercapai"), bukan galat umum.
- Model murah untuk pencarian dan pemetaan; model yang bisa melihat gambar hanya untuk input aset.
- **Keputusan bisnis terbuka (§13):** kunci platform dengan tagihan ke tenant, atau hanya kunci milik tenant.

## 10. Arsitektur teknis

- **Domain:** `TenantAiConfig`, `AiUsage`; konstanta izin; tidak ada logika.
- **Application:** `AiGate` (satu tempat yang memutuskan "boleh/tidak" dari keempat lapis dan batas bulanan, dipanggil di awal setiap endpoint AI), `AiConfigService`, `AiIntakeService`, `AiSearchService`, `AiSummaryService`, `AiMappingService`, antarmuka `IAiClient`.
- **Infrastructure:** adaptor penyedia, penulis `ai_usage`, migrasi.
- **Api:** `AiEndpoints.cs` (di samping `IntegrationEndpoints.cs`), memakai CSRF, sesi, dan pemeriksaan izin yang sama dengan endpoint lain.
- **Web:** `GET /api/ai/capabilities` mengembalikan fitur yang aktif untuk pengguna ini; UI hanya menampilkan tombol AI bila aktif. Halaman Administrasi → AI. Teks baru ditambahkan ke kamus Indonesia.
- **Tidak perlu** perubahan CSP browser: semua panggilan ke penyedia dilakukan dari server. Server perlu bisa keluar ke host penyedia (compose Coolify tidak membatasi keluar sekarang **[periksa di VPS produksi]**).
- **Layanan latar** tidak diperlukan pada v1 (semua sinkron dengan batas waktu). Ringkasan terjadwal menyusul bila diminta.

## 11. Pengujian

Mengikuti pola yang ada (xUnit dengan PostgreSQL asli, Playwright untuk UI). Semua memakai `FakeAiClient`, jadi tes tidak memanggil penyedia nyata dan tidak berbiaya.

**Unit/integrasi:**
- Mati default: tenant baru, semua endpoint AI → 403; `capabilities` kosong.
- Empat lapis: mematikan platform, tenant, fitur, atau peran masing-masing menutup fitur.
- Tenant A menyalakan, tenant B tidak: B tetap 403 (isolasi).
- Pemanggil tanpa izin biaya: konteks tidak memuat biaya; ringkasan menolak bila `send_costs=false`.
- `send_people=false`: nama tidak ada di permintaan yang dikirim ke `FakeAiClient` (tes memeriksa payload).
- Batas bulanan dan pembatas laju: lewat batas → `capped`/429, pemakaian tercatat.
- Keluaran tidak valid (di luar daftar putih filter, angka asing di ringkasan, tanggal tak masuk akal) → ditolak, status `invalid_output`.
- SSRF: endpoint privat, `http`, dan DNS yang berpindah ditolak.
- Kunci: tidak pernah muncul di respons API, audit, atau log; perubahan konfigurasi memerlukan masukan ulang kata sandi dan tercatat.
- Tidak ada jalur tulis: tes struktural yang memastikan endpoint AI tidak memanggil layanan penyusutan, periode, pelepasan, atau peran.

**Evaluasi mutu (bukan lulus/gagal biasa):** kumpulan kecil faktur Indonesia asli (target awal 30–50, dikumpulkan dari pilot) dan 40–60 kalimat pencarian, dengan jawaban benar yang diberi label manual. Metrik: akurasi per kolom untuk input aset, persentase kalimat pencarian yang menghasilkan filter benar tanpa diubah. **Ambang penerimaan belum ditetapkan**; ditetapkan bersama setelah melihat angka pertama. Jangan mengklaim "otomatis" sebelum ada angka.

**E2E:** alur input aset dengan `FakeAiClient` (usulan → ubah → simpan, ada penanda "dari AI"), pencarian (chip muncul dan bisa dihapus), halaman Administrasi → AI.

## 12. Tahapan

Ukuran relatif kasar (S/M/L), bukan janji waktu.

| Tahap | Isi | Ukuran | Bergantung pada |
|---|---|---|---|
| 0 | Daftar "perlu perhatian" berbasis aturan (bukan AI) | S–M | — |
| A | Fondasi: tabel, `AiGate`, izin, audit, `ai_usage`, halaman Administrasi → AI, `IAiClient` + `FakeAiClient` + satu adaptor, uji koneksi | M–L | persetujuan rancangan |
| B | Filter baru di API dan UI (holder, garansi, tanggal perolehan) lalu pencarian bahasa alami | M | A (bagian filter bisa jalan sendiri lebih dulu) |
| C | Input aset dari faktur/foto, dengan evaluasi pada faktur asli | L | A |
| D | Ringkasan bulanan dengan pemeriksaan angka | M | A |
| E | Pemetaan kolom impor | S | A |

Urutan yang disarankan: **0 → A → B → C**, lalu D dan E. Pilot pertama dengan rekan sungguhan sebaiknya berjalan **sebelum** C, supaya prioritas ditentukan oleh pemakaian nyata.

## 13. Keputusan terbuka dan hal yang belum diverifikasi

**Perlu keputusan Anda:**
1. **Kunci:** untuk pilot, apakah kunci platform dengan batas per tenant (paling mudah dicoba, tetapi kita menanggung biaya) atau hanya kunci milik tenant? Saran: dukung keduanya, mulai dengan kunci platform bertopi kecil untuk tenant demo.
2. **Penyedia dan model bawaan:** adaptor mana yang dibangun lebih dulu, dan model mana yang menjadi bawaan platform (nama model dibuat dapat dikonfigurasi, tidak ditanam).
3. **Tenant yang menuntut data tetap di dalam negeri:** apakah adaptor `openai_compatible` ke model di server tenant cukup, atau perlu penyedia di wilayah tertentu?
4. **Penyimpanan berkas yang dianalisis:** saran default tidak disimpan; setuju?
5. **Harga:** AI sebagai bagian paket atau tambahan berbayar.

**Belum saya verifikasi (jangan diperlakukan sebagai fakta):**
- Syarat penyedia soal pelatihan dari data, retensi, dan wilayah.
- Kualitas pembacaan faktur Indonesia dan akurasi pencarian dalam bahasa Indonesia; perlu diukur (§11).
- Izin yang dipakai form untuk kolom biaya dan cara peran bawaan diperbarui untuk tenant yang sudah ada **[periksa]**.
- Pemicu append-only mana yang bisa dipakai ulang untuk `ai_usage` **[periksa]**.
- Bahwa server produksi bisa keluar ke host penyedia **[periksa]**.
- Beban biaya nyata per tenant; ukur selama pilot sebelum menetapkan batas bawaan.

# Asset Management — Product Requirements Document (PRD)

Produk: **Annaba Enterprise Asset Management (EAM)**, dibangun di atas template *Annaba Identity & Access* (repo ini).
Versi: 0.1 (draft untuk review PO) · Tanggal: 2026-11-09 · Bahasa dokumen: Indonesia (istilah teknis tetap Inggris).
Prioritas: **P0** = wajib untuk MVP/acceptance, **P1** = wajib untuk rilis, **P2** = ekstensi/berikutnya.

> Dokumen ini adalah **PRD produk asset management**. File `docs/01-prd.md` yang lama adalah PRD template IAM dan tetap berlaku untuk bagian identitas & akses (login, MFA, SSO, user, role, audit). PRD ini hanya menambah modul asset di atasnya.

---

## 1. Latar belakang & tujuan

Perusahaan besar mengelola asset (perangkat IT, kendaraan, mesin, furnitur, properti) dengan sistem EAM seperti IBM Maximo, SAP Plant Maintenance, atau ServiceNow (HAM/SAM). Masalah yang mereka selesaikan hampir selalu sama: asset tidak terdata lengkap, tidak jelas siapa pemegangnya, perawatan telat, audit fisik tidak cocok dengan pembukuan, dan asset yang sudah rusak atau hilang masih tercatat.

**Tujuan produk:** satu sumber data asset yang benar (*single source of truth*) dengan jejak lengkap sepanjang siklus hidup asset — dari permintaan sampai pelepasan — yang aman, bisa diaudit, dan mudah dipakai orang non-teknis.

**Tujuan terukur (target setelah 3 bulan dipakai di satu organisasi):**
| Metrik | Target |
|---|---|
| Asset yang punya tag QR dan lokasi terisi | ≥ 95% |
| Selisih hasil audit fisik vs register | ≤ 2% |
| Asset punya pemegang/penanggung jawab jelas | 100% |
| Waktu mencari satu asset (cari → detail) | < 10 detik |
| Perawatan terjadwal selesai tepat waktu (jika modul maintenance aktif) | ≥ 85% |

## 2. Riset: apa yang dipakai perusahaan besar

Ringkasan dari riset web (sumber di §14). Banyak sumber adalah blog vendor, jadi dipakai sebagai pola umum, bukan fakta mutlak.

### 2.1 Kategori sistem
| Kategori | Contoh | Fokus |
|---|---|---|
| **EAM / CMMS** | IBM Maximo, SAP PM (S/4HANA), Oracle EAM, IFS | Asset fisik + perawatan (work order, PM, reliability). Maximo paling asset-sentris; SAP cocok bila perusahaan sudah di ERP SAP |
| **ITAM (HAM + SAM)** | ServiceNow ITAM | Perangkat IT + lisensi software, terhubung ke CMDB dan *discovery* |
| **Fixed asset accounting** | modul ERP (SAP FI-AA, Oracle FA) | Kapitalisasi, penyusutan, pelepasan, rekonsiliasi dengan buku besar |
| **Standar** | ISO 55000/55001 (asset management umum), ISO/IEC 19770-1 (ITAM) | Kerangka proses dan prinsip, bukan spesifikasi fitur |

### 2.2 Kapabilitas inti yang berulang di semua sistem
1. **Asset register terpusat**: ID unik, kategori/kelas, atribut, lokasi, pemilik/pemegang, status, hierarki parent-child (komponen), dokumen.
2. **Lifecycle**: ServiceNow memisahkan *Life Cycle Stage* (fase besar: procurement, operational, retirement) dari *Life Cycle Status* (status spesifik: In Use, In Maintenance, End of Support, Pending Disposal). Pola dua tingkat ini kita ikuti.
3. **Custody**: check-in/check-out, serah terima, riwayat pemegang.
4. **Maintenance**: preventive maintenance berbasis waktu atau meter, work order, job plan, tenaga kerja, sparepart; KPI MTBF dan MTTR.
5. **Verifikasi fisik**: tagging (barcode/QR/RFID) saat penerimaan, audit/stocktake berkala, selisih diklasifikasi dan diselesaikan. Praktik umum: audit sampling per kuartal + audit penuh tahunan; barcode sebagai default, RFID hanya untuk volume besar.
6. **Finansial**: nilai perolehan, umur manfaat, metode penyusutan, nilai buku, pelepasan, rekonsiliasi dengan akuntansi.
7. **Kontrol & kepatuhan**: approval, RBAC, audit trail, laporan, integrasi (API, ERP, HR, SSO).
8. **Tiga tahap kematangan data** (ISO/IEC 19770-1 Annex B): *Trustworthy Data* → *Lifecycle Integration* → *Optimization*. Ini dasar urutan fase kita: data yang benar dulu, baru otomasi.

### 2.3 Yang tidak kita tiru (di luar skala)
Reliability engineering lanjutan (FMEA, RCM), integrasi SCADA/IoT real-time, asset-performance-management berbasis AI, discovery agen jaringan, manajemen lisensi software penuh. Semua dicatat sebagai P2 / di luar cakupan (§4).

## 3. Persona

| Persona | Kebutuhan utama | Role template yang dipakai |
|---|---|---|
| **Asset Manager** | Visibilitas seluruh asset, laporan, kebijakan kategori, approval pelepasan | role baru `asset_manager` |
| **Asset Custodian / Admin Aset** | Input, tagging, serah terima, update lokasi, kelola audit fisik | role baru `asset_custodian` |
| **Asset User (karyawan)** | Lihat asset yang dipegang, ajukan permintaan, lapor rusak/hilang | role bawaan `user` |
| **Technician** | Terima & selesaikan work order, catat biaya/jam | role baru `technician` (fase maintenance) |
| **Finance Controller** | Nilai buku, penyusutan, rekonsiliasi, approval pelepasan | role baru `finance_controller` |
| **Auditor** | Baca saja: register, hasil audit fisik, audit log | `security_auditor` diperluas |
| **Tenant Admin / Super Admin** | Kelola user, role, kebijakan, organisasi | bawaan template |

## 4. Cakupan

**Masuk (in scope):**
- Asset fisik: perangkat IT, kendaraan, mesin/peralatan, furnitur, properti (sebagai catatan, bukan akuntansi properti penuh).
- Multi-organisasi (tenant) memakai mekanisme tenant yang sudah ada.
- Antarmuka Inggris + Bahasa Indonesia, tema terang/gelap (sudah ada di template).

**Keluar (out of scope) untuk rilis pertama:**
- Software asset management / lisensi (P2).
- Akuntansi lengkap (jurnal ke buku besar). Kita hitung penyusutan dan ekspor, tidak posting jurnal (P2: integrasi ERP).
- IoT / SCADA / pembaca RFID yang terhubung langsung (pembaca tetap, pelacakan lokasi). Awal: QR/barcode via kamera browser dan scanner USB yang meniru keyboard. Sejak 2026-11-10: kode tag RFID bisa dipasangkan ke aset dan dihitung massal dari daftar pembaca genggam ([14-rfid-design.md](14-rfid-design.md) tahap 0).
- Mode offline penuh. Service worker template **dilarang** menyimpan respons API (docs/06 §10, ada tes). Offline scan butuh tinjauan keamanan terpisah (P2).
- Aplikasi mobile native. Awal: web responsif/PWA yang sudah ada.

## 5. Fondasi yang dipakai ulang dari template

Ini menentukan pekerjaan kita lebih ringan, jadi dicatat eksplisit.

| Kebutuhan | Sudah ada di template | Yang ditambah |
|---|---|---|
| Login, MFA, SSO (OIDC), sesi, lock screen | Ya (`AuthService`, `MfaService`, `SsoEndpoints`) | Tidak ada |
| User, undangan, role, permission, access matrix | Ya; katalog di `api/src/AnnabaAsset.Domain/Security/Permissions.cs` | Permission dan role asset baru (§6.1) |
| Multi-tenant | Ya; entitas `ITenantScoped` + query filter otomatis per tenant di `AnnabaAssetDbContext` | Semua tabel asset **wajib** `ITenantScoped` |
| Audit trail append-only | Ya (`AuditWriter`, trigger DB) | Event asset (`asset.created`, `asset.assigned`, dst.) |
| Alur permintaan & persetujuan | Ya (`AccessRequestService`, `ApprovalService`) | Pola yang sama untuk permintaan asset, pelepasan |
| Tinjauan berkala | Ya (`AccessReviewService`, jadwal per tenant) | Pola dipakai ulang untuk **audit fisik** (stocktake) |
| Impor massal | Ya (`UserImportService`, `import-users-drawer.tsx`) | Impor asset CSV/XLSX |
| Email via outbox | Ya (`EmailDeliveryService`) | Template notifikasi asset |
| UI: tabel server-side, filter, drawer, dialog konfirmasi, kartu statistik, chart | Ya (`src/components/data`, `ui`, `charts`) | Layar asset memakai komponen ini |
| Navigasi berbasis permission | Ya (`src/config/nav.ts`) | Grup menu "Assets", "Maintenance", "Finance" |
| i18n EN/ID | Ya (`src/i18n`) | Kamus string asset |
| Dashboard, setting per tenant, ekspor data akun | Ya | Widget dan setting asset |
| Deploy (Docker, Coolify), CI, tes (xUnit+Testcontainers, vitest, Playwright) | Ya | Tes untuk modul baru |

**Konsekuensi arsitektur:** backend tetap .NET 10 + PostgreSQL + EF Core, frontend Next.js 15. Modul asset ditambah sebagai folder baru di tiap layer (`Domain/Entities/Assets`, `Application/Assets`, `Api/Endpoints/Asset*Endpoints.cs`, `src/app/(app)/assets`). Tidak ada teknologi baru yang wajib di MVP.

## 6. Kebutuhan fungsional

### 6.1 Role & permission baru
Tambahkan ke katalog `Permissions.cs` (format `resource.action`, deny by default, ditegakkan di server).

| Modul | Permission |
|---|---|
| Asset | `assets.read`, `assets.create`, `assets.update`, `assets.delete` (archive), `assets.assign`, `assets.transfer`, `assets.import`, `assets.export`, `assets.view_cost` (kritis: lihat nilai) |
| Master data | `asset_master.manage` (kategori, lokasi, vendor, cost center) |
| Permintaan | `asset_requests.create`, `asset_requests.approve` |
| Audit fisik | `stocktake.read`, `stocktake.manage`, `stocktake.count` |
| Maintenance | `maintenance.read`, `maintenance.manage`, `maintenance.execute` |
| Finance | `finance.read`, `finance.manage` (kritis: ubah kebijakan penyusutan), `disposal.approve` (kritis) |
| Laporan | `asset_reports.read`, `asset_reports.export` |

Role seed baru: `asset_manager`, `asset_custodian`, `technician`, `finance_controller`. Matriks lengkap dibuat di Fase 0 (`docs/asset-management/09-rbac-matrix-asset.md`).

### 6.2 Master data
| ID | Kebutuhan | Pri |
|---|---|---|
| MST-001 | **Kategori asset** hierarkis (mis. IT > Laptop), tiap kategori punya: prefix kode, umur manfaat default, metode penyusutan default, apakah butuh perawatan, **custom field** (teks, angka, tanggal, pilihan, ya/tidak) | P0 |
| MST-002 | **Lokasi** hierarkis (cabang > gedung > lantai > ruangan), kode unik per tenant, dapat diarsipkan | P0 |
| MST-003 | **Departemen / cost center** (referensi ke pemegang dan finance) | P0 |
| MST-004 | **Vendor / supplier** (nama, kontak, NPWP opsional, catatan) | P1 |
| MST-005 | **Model/tipe** (merek, model, spesifikasi default) agar input asset serupa cepat | P1 |
| MST-006 | Impor master data CSV dengan pratinjau dan laporan error per baris | P1 |

### 6.3 Asset register (inti)
| ID | Kebutuhan | Pri |
|---|---|---|
| AST-001 | Buat asset: nama, kategori, **asset tag** otomatis (prefix + urutan, tidak bisa duplikat, tidak bisa diubah setelah dibuat), serial number, model, lokasi, departemen, pemegang, tanggal & nilai perolehan, vendor, garansi sampai, catatan, custom field kategori | P0 |
| AST-002 | Daftar asset: pencarian server-side (tag, nama, serial), filter (kategori, status, lokasi, departemen, pemegang, garansi hampir habis), sortir, paginasi, pilihan kolom, **tombol `+ Add Asset` di header halaman** (bukan di sidebar, sama seperti aturan NAV-U1) | P0 |
| AST-003 | Halaman detail asset dengan tab: Overview, Riwayat (timeline), Pemegang, Lokasi, Dokumen, Maintenance, Finance | P0 |
| AST-004 | Edit asset dengan **kontrol versi optimistis** (kolom `version`, konflik dikembalikan sebagai error jelas) | P0 |
| AST-005 | **Hierarki asset** (induk-anak, mis. server berisi disk), cegah siklus | P1 |
| AST-006 | **Lampiran**: foto dan dokumen (invoice, garansi, manual); validasi tipe & ukuran; penyimpanan lewat adapter (awal: disk/DB, siap S3) | P0 (foto) / P1 (dokumen) |
| AST-007 | **Duplikasi** asset dan **bulk create** (mis. 20 kursi identik) dengan tag berurutan | P1 |
| AST-008 | **Arsip** (soft delete). Hard delete tidak ada; asset punya riwayat | P0 |
| AST-009 | **Impor massal** CSV/XLSX: unduh template, pratinjau, validasi per baris, commit atomik atau parsial dengan laporan; ekspor CSV/XLSX hasil filter | P1 |
| AST-010 | **Tag QR/barcode**: halaman cetak label (satu atau banyak), ukuran label bisa diatur, QR berisi URL stabil `/a/{tag}` | P0 |
| AST-011 | **Pindai** (scan) via kamera browser atau scanner USB: hasil scan membuka detail asset atau aksi cepat (serah terima, ubah lokasi) | P1 |
| AST-012 | Penyimpanan nilai uang dengan tipe desimal + kode mata uang (default IDR); tidak pernah `float` | P0 |
| AST-013 | Nilai (harga, nilai buku) hanya tampil bila punya `assets.view_cost`; server tidak mengirim field itu ke yang tidak berhak | P0 |

### 6.4 Lifecycle & status
Dua tingkat seperti ServiceNow: **Stage** (fase) dan **Status** (status spesifik).

```
Stage Procurement :  Requested → Approved → Ordered → Received
Stage Operational :  In Stock → In Use → In Maintenance → (kembali In Stock / In Use)
Stage Retirement  :  Pending Disposal → Disposed
Cabang khusus     :  Lost, Stolen (dari In Use/In Stock) → Written Off atau ditemukan kembali
```
| ID | Kebutuhan | Pri |
|---|---|---|
| LCY-001 | Tabel transisi yang diizinkan didefinisikan di **domain** (bukan UI) dan dicek ulang di dalam transaksi; transisi ilegal ditolak dengan kode error `invariant` | P0 |
| LCY-002 | Setiap transisi mencatat: siapa, kapan, dari-ke, alasan (wajib untuk Lost/Stolen/Disposal), dan masuk ke **timeline asset** dan **audit log** dalam transaksi yang sama | P0 |
| LCY-003 | Transisi sensitif (Lost, Stolen, Pending Disposal, Disposed) butuh konfirmasi, dan Disposal butuh approval (§6.9) | P0 |
| LCY-004 | Asset `Disposed`/`Written Off` bersifat read-only kecuali oleh role dengan permission kritis | P0 |
| LCY-005 | Pada tahap awal, Stage Procurement boleh dilewati (asset yang sudah ada diimpor langsung `In Use`/`In Stock`) | P0 |

### 6.5 Custody (serah terima)
| ID | Kebutuhan | Pri |
|---|---|---|
| CUS-001 | **Check-out** ke user, departemen, atau lokasi; tanggal, kondisi saat serah, catatan, tanggal kembali (opsional) | P0 |
| CUS-002 | **Check-in** (pengembalian) dengan kondisi saat kembali (baik/rusak ringan/rusak berat) | P0 |
| CUS-003 | **Transfer** antar user/departemen/lokasi dengan riwayat; opsi approval | P1 |
| CUS-004 | Satu asset hanya satu pemegang aktif (constraint DB: partial unique index pada penugasan aktif) | P0 |
| CUS-005 | **Berita acara serah terima** (PDF/cetak) dengan tanda terima digital sederhana: pemegang menekan "Saya terima" setelah login | P1 |
| CUS-006 | Notifikasi email (outbox) ke pemegang saat diberi atau diambil asset, dan pengingat jatuh tempo pengembalian | P1 |
| CUS-007 | Offboarding: saat user dinonaktifkan/akun ditutup (alur *Account Closure* template), daftar asset yang masih dipegang muncul sebagai tugas yang harus ditutup | P1 |
| CUS-008 | Halaman **"Asset Saya"** untuk semua user: yang dipegang, riwayat, tombol lapor rusak/hilang | P0 |

### 6.6 Permintaan asset (request)
Memakai pola `AccessRequestService`.
| ID | Kebutuhan | Pri |
|---|---|---|
| REQ-001 | Karyawan mengajukan permintaan asset (jenis, alasan, tanggal dibutuhkan) | P1 |
| REQ-002 | Approval satu tingkat oleh atasan/asset manager; keputusan + alasan tercatat dan diaudit | P1 |
| REQ-003 | Permintaan disetujui menghasilkan tugas penyediaan untuk custodian; saat asset ditugaskan, permintaan ditutup otomatis | P1 |
| REQ-004 | Approval multi-tingkat dan aturan berdasarkan nilai (mis. > Rp 50 jt butuh Finance) | P2 |
| REQ-005 | **Lapor kerusakan/kehilangan** oleh user, membuat tiket ke custodian | P1 |

### 6.7 Audit fisik (stocktake)
Memakai pola `AccessReviewService` (kampanye + item + hasil). Ini fitur penentu kepercayaan data.
| ID | Kebutuhan | Pri |
|---|---|---|
| STK-001 | **Kampanye audit**: nama, cakupan (lokasi/kategori/departemen), tanggal mulai-akhir, penghitung yang ditugaskan; daftar asset yang diharapkan dibekukan (snapshot) saat dimulai | P1 |
| STK-002 | **Hitung** dengan scan QR atau centang manual: tiap asset dicatat `Found` / `Missing` / `Found at other location` / `Damaged`, plus foto opsional | P1 |
| STK-003 | Scan asset yang **tidak ada di snapshot** dicatat sebagai `Unexpected` (kandidat asset tak terdata) | P1 |
| STK-004 | **Rekonsiliasi**: tiap selisih diklasifikasikan (salah data, belum tercatat pindah, hilang, salah baca) lalu diselesaikan (koreksi lokasi, tandai Lost, buat asset baru) atau dijelaskan; kampanye hanya bisa ditutup bila semua selisih berstatus selesai | P1 |
| STK-005 | Laporan hasil: ditemukan %, hilang, tak terduga, daftar tindakan; ekspor PDF/XLSX untuk auditor | P1 |
| STK-006 | Jadwal berulang per tenant (kuartalan sampling, tahunan penuh) dengan sampling acak | P2 |
| STK-007 | Penghitungan mode sibuk/offline | P2 (butuh tinjauan keamanan, lihat §4) |

### 6.8 Maintenance (CMMS ringan)
| ID | Kebutuhan | Pri |
|---|---|---|
| MNT-001 | **Work order** (korektif): judul, asset, prioritas, deskripsi, pelapor, penerima tugas, status (`Open → Assigned → In Progress → Completed → Closed`, `Cancelled`) | P1 |
| MNT-002 | **Jadwal preventive maintenance** berbasis interval waktu (harian/mingguan/bulanan/tahunan); job otomatis membuat work order sebelum jatuh tempo | P1 |
| MNT-003 | **Job plan / checklist** yang bisa dipakai ulang; hasil checklist disimpan | P1 |
| MNT-004 | Catat biaya (jasa, sparepart, vendor) dan jam kerja pada work order; total biaya terlihat di asset | P1 |
| MNT-005 | Asset berstatus `In Maintenance` otomatis saat WO berjalan dan kembali saat selesai | P1 |
| MNT-006 | KPI: MTTR, jumlah kerusakan, kepatuhan PM, biaya per asset (**MTBF hanya dihitung bila ada cukup data kejadian; tidak ditampilkan menyesatkan**) | P1 |
| MNT-007 | Jadwal berbasis meter (km, jam pakai) | P2 |
| MNT-008 | Stok sparepart dan reservasi | P2 |
| MNT-009 | Ranking kekritisan (criticality) asset (A/B/C) memengaruhi prioritas dan SLA | P2 |

### 6.9 Finance & penyusutan
Aturan akuntansi **harus divalidasi akuntan/Finance klien**. Lihat risiko R-03.
| ID | Kebutuhan | Pri |
|---|---|---|
| FIN-001 | Per asset: nilai perolehan, nilai residu, umur manfaat, tanggal mulai pakai, metode (**garis lurus** dan **saldo menurun**), kapitalisasi (ya/tidak) | P1 |
| FIN-002 | **Ambang kapitalisasi** per tenant: di bawah ambang asset dicatat sebagai "non-kapital" (tetap terlacak, tidak disusutkan) | P1 |
| FIN-003 | Jadwal penyusutan dihitung deterministik; nilai buku saat ini terlihat di detail dan laporan | P1 |
| FIN-004 | **Proses penyusutan bulanan** (job terjadwal + tombol manual) menghasilkan baris penyusutan per periode; **periode yang sudah ditutup tidak bisa diubah**, koreksi lewat entri penyesuaian | P1 |
| FIN-005 | **Pelepasan (disposal)**: jenis (jual, hibah, rusak/dibuang, hilang), nilai jual, laba/rugi pelepasan, approval Finance | P1 |
| FIN-006 | Ekspor penyusutan/pelepasan ke CSV/XLSX untuk diimpor ke sistem akuntansi | P1 |
| FIN-007 | Dukungan penyusutan fiskal (kelompok harta pajak) sebagai kebijakan kedua berdampingan dengan komersial | P2 |
| FIN-008 | Revaluasi, impairment, lease (PSAK 73) | di luar cakupan |
| FIN-009 | Posting jurnal otomatis ke ERP | P2 |

### 6.10 Dashboard & laporan
| ID | Kebutuhan | Pri |
|---|---|---|
| RPT-001 | Dashboard asset: total, per status, per kategori, per lokasi, nilai total (bila berhak), garansi hampir habis, perawatan jatuh tempo, selisih audit terakhir; tiap widget punya state loading/kosong/error | P0 |
| RPT-002 | Laporan standar: register asset, asset per pemegang, asset per lokasi, garansi, riwayat perpindahan, asset hilang, penyusutan, pelepasan, biaya perawatan | P1 |
| RPT-003 | Semua laporan: filter, ekspor CSV/XLSX, dan **ekspor ikut permission** (kolom nilai tersembunyi bila tak berhak) | P1 |
| RPT-004 | Laporan terjadwal via email | P2 |

### 6.11 Notifikasi & integrasi
| ID | Kebutuhan | Pri |
|---|---|---|
| NTF-001 | Notifikasi email (outbox) dan di dalam aplikasi: penugasan, persetujuan, garansi/PM jatuh tempo, selisih audit | P1 |
| INT-001 | **REST API** terdokumentasi (OpenAPI) dengan API key per tenant, scope baca/tulis, rate limit | P1 |
| INT-002 | Webhook untuk event asset (dibuat, ditugaskan, status berubah) | P2 |
| INT-003 | Sinkron direktori karyawan (SCIM / impor HR) | P2 |
| INT-004 | Konektor ERP/akuntansi | P2 |

## 7. Alur pengguna utama (ringkas)

1. **Onboarding asset lama:** Custodian impor CSV → pratinjau + perbaiki error → asset terdaftar `In Use`/`In Stock` → cetak label QR → tempel → scan untuk memverifikasi lokasi.
2. **Pengadaan baru:** Karyawan ajukan → Manager setujui → Custodian terima barang, buat asset (`Received` → `In Stock`) → tag QR → check-out ke karyawan → penerima konfirmasi.
3. **Rusak:** User lapor → WO dibuat → teknisi kerjakan, catat biaya → asset kembali `In Use`. Bila tidak layak: `Pending Disposal` → approval Finance → `Disposed`.
4. **Audit fisik:** Manager buat kampanye → penghitung scan per ruangan → sistem tandai selisih → custodian rekonsiliasi → Manager tutup kampanye → laporan untuk auditor.
5. **Karyawan keluar:** Account Closure memicu daftar asset yang harus dikembalikan → check-in → akun ditutup.

Dokumen alur detail (termasuk jalur gagal) dibuat di Fase 0: `docs/asset-management/02-user-flows.md`.

## 8. Model data (garis besar)

Semua tabel di bawah `ITenantScoped` (kolom `TenantId`, query filter otomatis). Nama final ditetapkan di `07-data-model-asset.md` (Fase 0).

```
asset_categories (id, parent_id, name, code_prefix, default_useful_life_months, default_depreciation_method, requires_maintenance, custom_field_defs jsonb)
locations        (id, parent_id, code, name, type, archived_at)
cost_centers     (id, code, name)
vendors          (id, name, contact, tax_id)
asset_models     (id, category_id, brand, model, default_specs jsonb)
assets           (id, tag UQ(tenant,tag), name, category_id, model_id, serial_no, stage, status, location_id, cost_center_id,
                  current_holder_user_id, parent_asset_id, vendor_id, acquisition_date, acquisition_cost numeric(18,2), currency,
                  warranty_until, custom_fields jsonb, version, archived_at, created_at/by, updated_at/by)
asset_assignments(id, asset_id, holder_type, holder_id, from_ts, to_ts, condition_out, condition_in, note)   -- partial UQ(asset_id) WHERE to_ts IS NULL
asset_events     (id, asset_id, ts, actor_id, type, from_status, to_status, reason, meta jsonb)              -- timeline, append-only
asset_attachments(id, asset_id, kind, file_ref, content_type, size, uploaded_by)
asset_requests   (id, requester_id, type, reason, needed_by, status, decided_by, decided_at, fulfilled_asset_id)
stocktakes / stocktake_items / stocktake_findings
work_orders / maintenance_schedules / job_plans / wo_costs
depreciation_policies / depreciation_entries (period UQ per asset) / disposals / fiscal_periods
```
Aturan kunci: uang `numeric(18,2)` + mata uang; semua timestamp UTC; tag unik per tenant; riwayat (`asset_events`, `depreciation_entries`) append-only; pencarian memakai index trigram/`text_pattern_ops`.

## 9. Kebutuhan non-fungsional

| ID | Kebutuhan |
|---|---|
| NFR-SEC-1 | Seluruh otorisasi di server, deny by default; tes otomatis memastikan tiap endpoint asset punya permission (pola tes template). Isolasi tenant: tes lintas-tenant wajib untuk setiap endpoint baru |
| NFR-SEC-2 | Upload: batasi tipe & ukuran, cek konten (bukan hanya ekstensi), nama file tidak dipakai sebagai path, disajikan dengan `Content-Disposition` dan CSP aman |
| NFR-SEC-3 | Impor/ekspor: proteksi formula injection di CSV/XLSX (awalan `=`, `+`, `-`, `@`); batas ukuran dan jumlah baris |
| NFR-SEC-4 | Data nilai (cost) dibatasi permission di level server, termasuk di ekspor dan API |
| NFR-AUD | Semua perubahan asset, custody, status, finance menulis audit dalam transaksi yang sama; mencatat diff aman sebelum/sesudah |
| NFR-PERF | p95 < 300 ms untuk daftar asset pada 100.000 asset/tenant (index, paginasi server, tanpa N+1); impor 10.000 baris < 2 menit di background |
| NFR-REL | Impor, penyusutan bulanan, pembuatan WO terjadwal: idempoten dan dapat diulang; job tercatat dan terlihat statusnya |
| NFR-A11Y | WCAG 2.1 AA, operasi keyboard; scan punya alternatif input manual |
| NFR-RESP | Terverifikasi di 1440, 1366, 1024, 768, 390, 375 px; layar scan dioptimalkan untuk ponsel |
| NFR-I18N | Semua teks lewat `t()`, kamus EN dan ID lengkap; format tanggal, angka, dan IDR mengikuti locale |
| NFR-TEST | Unit + integrasi (Testcontainers) + e2e Playwright + a11y; tes per slice, regresi penuh di gerbang rilis (sesuai kebiasaan template) |
| NFR-OPS | Migrasi dijalankan sebagai langkah rilis, bukan saat boot; backup & restore diuji; runbook diperbarui |
| NFR-MNT | Modul asset terpisah per layer; tidak mengubah perilaku IAM yang sudah lulus tes |

## 10. Keputusan terbuka (perlu jawaban PO)

Setiap butir punya rekomendasi default. Bila PO setuju "sesuai rekomendasi", pekerjaan jalan.

| ID | Keputusan | Rekomendasi | Alternatif |
|---|---|---|---|
| AD-01 | Jenis asset yang jadi fokus pertama | **Perangkat IT + aset kantor umum** (kategori kustom, bisa tambah kendaraan/mesin) | Fokus pabrik/mesin (lebih ke maintenance) |
| AD-02 | Siapa pengguna awal | Satu organisasi internal dulu (tenant pertama), multi-tenant sudah siap | SaaS banyak klien dari awal |
| AD-03 | Perawatan masuk MVP? | **Tidak**, masuk Fase 4 | Masuk MVP bila fokus asset mesin |
| AD-04 | Finance/penyusutan masuk MVP? | **Tidak**, Fase 5, setelah register & audit fisik stabil | Masuk lebih awal bila Finance mendesak |
| AD-05 | Tag fisik | **QR code** (kamera ponsel/browser) + dukungan scanner USB; RFID bertahap (tahap 0 selesai: identitas tag dan hitung massal) | Barcode 1D / RFID |
| AD-06 | Penyimpanan file | Adapter; awal **disk/volume server** atau DB untuk foto kecil, S3-kompatibel untuk produksi | Langsung S3/MinIO |
| AD-07 | Format tag | `{PREFIX}-{TAHUN}-{URUT}` mis. `IT-2026-000123` | Angka murni |
| AD-08 | Mata uang | IDR default, kode mata uang disimpan per nilai | Multi-currency penuh dengan kurs (P2) |
| AD-09 | Metode penyusutan awal | Garis lurus + saldo menurun; fiskal P2 | Hanya garis lurus |
| AD-10 | Pemegang asset | Satu pemegang aktif (user) + lokasi/departemen | Pemegang jamak, asset bersama |
| AD-11 | Integrasi pertama | API REST + ekspor file | Konektor ERP spesifik (perlu tahu ERP klien) |
| AD-12 | Rebrand template | Jalankan `scripts/init-project.mjs` di Fase 0 dengan nama dan domain produk final | Pertahankan nama "Annaba Asset" |

**Pertanyaan ke PO:** (1) siapa pengguna & berapa perkiraan jumlah asset? (2) apa ERP/akuntansi yang dipakai klien? (3) apakah ada kebijakan kapitalisasi & umur manfaat yang sudah baku? (4) apakah ada template label/QR dan standar kode asset yang sudah berjalan? (5) data asset lama ada di mana (Excel?) dan seberapa bersih?

## 11. Rencana kerja bertahap

Mengikuti cara kerja template: **slice vertikal** kecil (DB → API → UI → tes → laporan singkat), tiap slice punya Definition of Done, dan tidak ditandai selesai tanpa bukti tes. Urutan mengikuti kematangan data ISO 19770-1: data benar → siklus hidup → optimasi.

### Ringkasan fase
| Fase | Nama | Hasil | Perkiraan* |
|---|---|---|---|
| 0 | Fondasi & desain | Rebrand, desain detail, RBAC asset, kerangka modul | 1 minggu |
| 1 | **Asset Register (MVP)** | Master data, CRUD asset, label QR, impor/ekspor, dashboard dasar | 3–4 minggu |
| 2 | Custody & Request | Check-out/in, transfer, "Asset Saya", permintaan, offboarding | 2–3 minggu |
| 3 | Verifikasi fisik | Scan, stocktake, rekonsiliasi, laporan audit | 2–3 minggu |
| 4 | Maintenance | Work order, PM terjadwal, biaya, KPI | 3 minggu |
| 5 | Finance | Penyusutan, pelepasan, ekspor akuntansi | 3 minggu |
| 6 | Laporan & integrasi | Laporan lengkap, API key, notifikasi, webhook awal | 2 minggu |
| 7 | Hardening & rilis | Keamanan, performa, a11y, UAT, runbook, deploy | 2 minggu |

*Perkiraan kasar untuk 1–2 developer, belum termasuk menunggu review PO. Dikonfirmasi ulang di akhir Fase 0.

### Fase 0 — Fondasi & desain
| # | Tugas | Selesai bila |
|---|---|---|
| 0.1 | PO menjawab keputusan AD-01…AD-12 | Tercatat di `docs/asset-management/04-decisions.md` |
| 0.2 | Pastikan template jalan: `npm ci`, `npm run db:up`, `api:run`, `npm test`, `npm run api:test` | Semua hijau di mesin dev |
| 0.3 | Jalankan `scripts/init-project.mjs` (nama produk + domain) dan ganti logo | Build & tes hijau setelah rename |
| 0.4 | Rapikan dokumen template: tandai `docs/14…22` sebagai riwayat template, mulai folder `docs/asset-management/` | Struktur dokumen jelas |
| 0.5 | Tulis dokumen desain: user flows, IA & inventori layar, ERD, spesifikasi API, matriks RBAC asset | Direview PO |
| 0.6 | Prototipe layar utama (daftar asset, detail, form, scan) memakai komponen yang ada | PO menyetujui tampilan |
| 0.7 | Tambah kerangka: folder modul di tiap layer, permission baru di `Permissions.cs`, role seed, grup menu "Assets" di `nav.ts` | Proyek build; tes otorisasi lulus |

### Fase 1 — Asset Register (MVP)
| Slice | Isi | Kebutuhan |
|---|---|---|
| 1.1 | Master data: kategori (+custom field), lokasi, cost center. Migrasi, API, layar kelola | MST-001…003 |
| 1.2 | Asset CRUD: buat, daftar server-side, detail, edit (versi), arsip, tag otomatis, audit | AST-001…004, 008, 012, 013 |
| 1.3 | Foto & dokumen lampiran (adapter penyimpanan) | AST-006 |
| 1.4 | Label QR: halaman cetak, URL `/a/{tag}` | AST-010 |
| 1.5 | Impor CSV + ekspor, bulk create, duplikasi | AST-007, 009 |
| 1.6 | Dashboard asset dasar | RPT-001 |
| 1.7 | Vendor, model, hierarki asset | MST-004, 005, AST-005 |

**Gerbang MVP:** 1.1–1.6 selesai, tes lintas-tenant dan otorisasi hijau, e2e "buat→cari→edit→arsip→cetak label" hijau, impor 5.000 baris uji lolos.

### Fase 2 — Custody & Request
Slice: 2.1 lifecycle (stage/status + transisi + timeline) · 2.2 check-out/check-in · 2.3 "Asset Saya" + lapor rusak/hilang · 2.4 transfer & berita acara · 2.5 permintaan & approval · 2.6 integrasi offboarding/Account Closure · 2.7 notifikasi email.
Kebutuhan: LCY-*, CUS-*, REQ-001…003, 005, NTF-001 (sebagian).

### Fase 3 — Verifikasi fisik
Slice: 3.1 scan (kamera + scanner USB) · 3.2 kampanye stocktake + snapshot · 3.3 penghitungan + temuan · 3.4 rekonsiliasi & penutupan · 3.5 laporan audit.
Kebutuhan: AST-011, STK-001…005.

### Fase 4 — Maintenance
Slice: 4.1 work order korektif · 4.2 job plan/checklist · 4.3 PM terjadwal + job · 4.4 biaya & status asset otomatis · 4.5 KPI (MTTR, kepatuhan PM, biaya).
Kebutuhan: MNT-001…006.

### Fase 5 — Finance
Slice: 5.1 kebijakan penyusutan & kapitalisasi · 5.2 kalkulator + jadwal (dengan tes angka dari akuntan) · 5.3 proses bulanan + penutupan periode · 5.4 disposal + approval · 5.5 ekspor akuntansi.
Kebutuhan: FIN-001…006.

### Fase 6 — Laporan & integrasi
Slice: 6.1 laporan standar + ekspor berizin · 6.2 API key + OpenAPI + rate limit · 6.3 notifikasi lanjutan.
Kebutuhan: RPT-002, 003, INT-001, NTF-001.

### Fase 7 — Hardening & rilis
Tinjauan keamanan (OWASP ASVS L2 untuk modul baru, upload, impor), uji performa 100k asset, a11y & responsif, UAT bersama pengguna, backup/restore, runbook, deploy staging → produksi.

### Siklus kerja per slice (dipakai terus)
1. **Spesifikasi kecil:** kebutuhan yang dikerjakan + kriteria penerimaan (ditulis sebelum kode).
2. **Backend:** entitas + migrasi EF → service → endpoint → permission → audit.
3. **Tes backend:** xUnit/Testcontainers: aturan domain, otorisasi, **isolasi tenant**, jalur gagal.
4. **Frontend:** layar memakai komponen yang ada, semua state (loading/kosong/error/izin ditolak), string EN+ID.
5. **Tes UI:** vitest untuk komponen; Playwright untuk alur utama + a11y.
6. **Bukti & laporan:** `docs/asset-management/slice-N.M-report.md` berisi apa yang dibuat, hasil tes, celah yang tersisa.
7. **Review PO** sebelum slice berikutnya.

### Definition of Done (berlaku untuk setiap slice)
- [ ] Kebutuhan terkait terpenuhi sesuai kriteria penerimaan
- [ ] Endpoint punya permission eksplisit dan tes penolakan
- [ ] Tes lintas-tenant membuktikan data tenant lain tidak terbaca/tertulis
- [ ] Perubahan tercatat di audit log dengan diff aman
- [ ] `npm run typecheck && npm run lint && npm test` dan `npm run api:test` hijau
- [ ] Playwright untuk alur utama hijau; tidak ada pelanggaran axe berat
- [ ] Teks EN + ID lengkap; tampilan benar di 375 dan 1440 px
- [ ] Migrasi dapat diterapkan dari nol dan dari versi sebelumnya
- [ ] Laporan slice ditulis

## 12. Risiko & mitigasi

| ID | Risiko | Dampak | Mitigasi |
|---|---|---|---|
| R-01 | Scope melebar jadi ERP penuh | Jadwal molor | Ikuti fase; P2 tidak dikerjakan sebelum PO setuju |
| R-02 | Data asset lama kotor / tidak lengkap | Impor gagal, kepercayaan turun | Pratinjau + laporan error per baris; pembersihan bersama klien sebelum Fase 1 selesai |
| R-03 | Aturan akuntansi (PSAK 16, ambang kapitalisasi, penyusutan fiskal) salah | Angka keuangan salah | Validasi dengan akuntan klien sebelum Fase 5; tes angka dari contoh nyata; kebijakan bisa dikonfigurasi, bukan hard-coded |
| R-04 | Kebocoran data lintas tenant | Insiden serius | Query filter template + tes lintas-tenant wajib di tiap endpoint |
| R-05 | Nilai asset terlihat orang tak berhak | Kebocoran data sensitif | Permission `assets.view_cost` di server, termasuk ekspor |
| R-06 | Pemindaian kamera tidak andal di perangkat tertentu | Adopsi rendah | Fallback input manual dan scanner USB; uji di perangkat nyata |
| R-07 | Fitur offline diminta lebih awal | Konflik dengan aturan service worker | Dijadwalkan sebagai P2 dengan tinjauan keamanan |
| R-08 | Performa daftar/laporan pada volume besar | Lambat | Index sejak awal, paginasi server, uji 100k asset di Fase 7 (dan sampel di Fase 1) |
| R-09 | Impor/ekspor jadi vektor serangan (formula injection, file besar) | Keamanan | NFR-SEC-2/3, batas ukuran, validasi |

## 13. Kriteria keberhasilan rilis pertama (MVP, Fase 1–3)
- Satu organisasi dapat mengimpor asset lamanya, mencetak dan menempel label QR, menyerahkan asset ke karyawan, dan menjalankan satu audit fisik penuh sampai laporan.
- Semua alur dilakukan oleh peran yang tepat; peran lain tidak bisa mengakses.
- Seluruh perubahan dapat ditelusuri di audit log dan timeline asset.

## 14. Sumber riset

Catatan: sebagian besar adalah blog/komparasi vendor; dipakai untuk pola umum. Rujukan standar dan akuntansi perlu dicek ke teks resminya.

- [IBM Maximo vs SAP EAM: Full 2026 Comparison (Facilio)](https://facilio.com/blog/ibm-maximo-vs-sap-eam/)
- [IBM Maximo vs SAP EAM (Reliability Magazine)](https://reliamag.com/topics/guides/ibm-maximo-vs-sap-eam)
- [IBM Maximo Application Suite Features (G2)](https://www.g2.com/products/ibm-maximo-application-suite/features)
- [ISO 55000:2024 Asset management (ISO)](https://www.iso.org/standard/83053.html)
- [ISO/IEC 19770-1:2017 IT asset management systems (IEC)](https://webstore.iec.ch/en/publication/62222)
- [ServiceNow: Definitions of life-cycle values for tangible CIs](https://www.servicenow.com/docs/r/zS6yb8e~gR8BPjeviYdV9g/qsb_05MdO8FnwZTVEvPaRA)
- [ServiceNow Community: Connecting HAM, SAM, CMDB](https://www.servicenow.com/community/ham-forum/a-practical-servicenow-itam-series-connecting-ham-sam-cmdb/m-p/3560879)
- [IBM: MTTR vs. MTBF](https://www.ibm.com/blog/mttr-vs-mtbf/)
- [IBM Support: Maximo PM troubleshooting](https://www.ibm.com/support/pages/node/100731)
- [InvGate: Physical inventory of IT assets (QR, barcode, RFID)](https://blog.invgate.com/physical-inventory-it-assets)
- [AssetVue: Auditing discrepancies in RFID asset systems](https://www.assetvue.com/blog/how-to-audit-inventory-discrepancies-in-rfid-asset-systems)
- [Hardware Asset Management Best Practices](https://hardwareassetmanagement-com.pages.dev/best-practices/)
- [IAI: ED PSAK 16 (aset tetap)](https://web.iaiglobal.or.id/assets/files/file_publikasi/ED%20PSAK%2016%20%2826%20Juni%2015%29.pdf)

**Belum terverifikasi dari sumber primer (cek sebelum Fase 5):** isi PSAK 16 versi terbaru (revisi 2024), ambang kapitalisasi (kebijakan entitas, tidak ada angka baku), dan pengelompokan penyusutan fiskal Indonesia.

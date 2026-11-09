# Asset Management — Desain Fase 1 (Asset Register)

Melengkapi PRD §6.2–6.4 dan §8 untuk slice 1.1–1.2. Bagian Fase 2+ didesain saat fasenya dimulai.

## 1. RBAC (Fase 1)

| Permission | super_admin | asset_manager | asset_custodian | security_auditor | user |
|---|:-:|:-:|:-:|:-:|:-:|
| `assets.read` | ✓ | ✓ | ✓ | ✓ | – |
| `assets.create` / `assets.update` | ✓ | ✓ | ✓ | – | – |
| `assets.delete` (arsip) | ✓ | ✓ | – | – | – |
| `assets.view_cost` (kritis) | ✓ | ✓ | – | ✓ | – |
| `asset_master.manage` | ✓ | ✓ | – | – | – |
| `asset_master.read` | ✓ | ✓ | ✓ | ✓ | – |

Catatan: `asset_master.read` ditambahkan agar custodian dapat memilih kategori/lokasi tanpa hak mengubah. Permission lain di PRD §6.1 ditambahkan pada fasenya. Role `asset_manager` dan `asset_custodian` adalah role sistem (tidak protected, bisa diedit per tenant).

## 2. Model data Fase 1

```
asset_categories(id, tenant_id, parent_id null, name, code_prefix, default_useful_life_months null,
                 requires_maintenance bool, custom_field_defs jsonb, archived_at, version)
   UQ(tenant_id, code_prefix) WHERE archived_at IS NULL ; UQ(tenant_id, parent_id, lower(name)) aktif
locations(id, tenant_id, parent_id null, code, name, type, archived_at, version)
   UQ(tenant_id, code) ; UQ(tenant_id, parent_id, lower(name)) aktif
cost_centers(id, tenant_id, code, name, archived_at, version)   UQ(tenant_id, code)
assets(id, tenant_id, tag, name, category_id, serial_no null, stage, status, location_id null, cost_center_id null,
       acquisition_date null, acquisition_cost numeric(18,2) null, currency char(3), warranty_until null,
       notes null, custom_fields jsonb, version, archived_at, created_at, created_by, updated_at, updated_by)
   UQ(tenant_id, tag) ; IDX(tenant_id, status) ; IDX(tenant_id, category_id) ; IDX(tenant_id, location_id)
   pencarian: IDX trigram pada lower(name), lower(tag), lower(serial_no) (pg_trgm)
asset_events(id, tenant_id, asset_id, ts, actor_id, type, from_status null, to_status null, reason null, meta jsonb)   -- append-only
asset_tag_counters(tenant_id, prefix, year, last)  PK(tenant_id, prefix, year)
```
Aturan:
- Tag = `{category.code_prefix}-{year}-{last+1 zero-pad 6}`; counter dinaikkan dengan `INSERT … ON CONFLICT DO UPDATE … RETURNING` dalam transaksi yang sama dengan insert asset.
- Kategori yang sudah punya asset: `code_prefix` tidak bisa diubah. Kategori/lokasi/cost center dengan asset aktif tidak bisa diarsipkan.
- Hierarki kategori dan lokasi: kedalaman maks 6; cegah siklus saat pindah induk.
- `custom_fields` divalidasi terhadap `custom_field_defs` kategori (tipe: text, number, date, select, bool; `required`).
- Fase 1 hanya memakai status `InStock`, `InUse`, `Retired`; lifecycle penuh di Fase 2 (LCY-*). Enum disiapkan lengkap agar tidak perlu migrasi ulang.

## 3. API (Fase 1)

Semua di bawah `/api/...`, session cookie + CSRF seperti endpoint template; semua kebijakan diperiksa di server.

| Method & path | Permission | Keterangan |
|---|---|---|
| `GET /asset-categories` · `POST` · `PUT /{id}` · `POST /{id}/archive` | `asset_master.read` / `.manage` | pohon atau daftar datar |
| `GET /locations` · `POST` · `PUT /{id}` · `POST /{id}/archive` | idem | |
| `GET /cost-centers` · `POST` · `PUT /{id}` · `POST /{id}/archive` | idem | |
| `GET /assets?q=&categoryId=&status=&locationId=&costCenterId=&archived=&sort=&page=&pageSize=` | `assets.read` | server-side, `pageSize` ≤ 100 |
| `GET /assets/{id}` · `GET /assets/by-tag/{tag}` | `assets.read` | `cost` hanya bila `assets.view_cost` |
| `POST /assets` | `assets.create` | mengembalikan asset + tag |
| `PUT /assets/{id}` (body memuat `version`) | `assets.update` | 409 `conflict` bila versi usang |
| `POST /assets/{id}/archive` · `/restore` | `assets.delete` | alasan wajib saat arsip |
| `GET /assets/{id}/events` | `assets.read` | timeline |

Kode error mengikuti template: `validation` (400), `denied` (403), `not_found` (404), `conflict` (409), `invariant` (409/422).

## 4. Layar (Fase 1)

| Rute | Isi | Permission menu |
|---|---|---|
| `/assets` | daftar asset + filter + tombol `+ Add Asset` (header) | `assets.read` |
| `/assets/[id]` | detail: Overview, Riwayat | `assets.read` |
| `/assets/categories` | kelola kategori + custom field | `asset_master.read` |
| `/assets/locations` | kelola lokasi (pohon) | `asset_master.read` |
| `/assets/cost-centers` | kelola cost center | `asset_master.read` |

Menu: grup baru **Assets** di `src/config/nav.ts` (Asset Register, Categories, Locations, Cost Centers). "Add Asset" tidak di sidebar.

## 5. Audit event (Fase 1)
`asset.created`, `asset.updated` (diff aman), `asset.archived`, `asset.restored`, `asset_category.*`, `location.*`, `cost_center.*`. Nilai `acquisition_cost` ikut di diff hanya sebagai ada/tidak berubah bila pembaca audit tak punya `assets.view_cost`.

## 6. Tes wajib (Fase 1)
- Otorisasi: setiap endpoint ditolak tanpa permission; `cost` tidak ada di JSON tanpa `assets.view_cost`.
- Isolasi tenant: tenant B tidak bisa membaca/mengubah/menemukan asset, kategori, lokasi tenant A (by id, by tag, via pencarian).
- Tag: unik dan berurutan, dua pembuatan paralel tidak menghasilkan tag sama.
- Konkurensi: PUT dengan versi usang → 409.
- Validasi custom field; siklus hierarki ditolak; arsip kategori berisi asset ditolak.

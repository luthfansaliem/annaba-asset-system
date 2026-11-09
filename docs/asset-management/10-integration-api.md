# Integrasi: API key dan webhook

Untuk sistem lain (ERP, BI, helpdesk). Dikelola di **Administrasi → Integrasi** oleh yang punya izin `integrations.manage` (hanya Super Admin secara bawaan). Membuat kunci/rahasia meminta konfirmasi kata sandi baru.

## API key (baca-saja)
- Panggil `GET https://<host>/api/integration/v1/...` dengan header `Authorization: Bearer aak_...`. Kunci ditampilkan **sekali** saat dibuat; yang disimpan hanya hash berkunci (HMAC) dan awalan untuk dikenali.
- Cakupan: `assets:read` (aset, kategori, lokasi, riwayat), `costs:read` (menambah biaya perolehan; perlu `assets:read`), `finance:read` (angka penyusutan; perlu `costs:read`).
- Hanya GET/HEAD; metode lain dijawab 405. Cookie sesi **tidak** dihitung di jalur ini. Kunci salah/hilang/dicabut/kedaluwarsa semua dijawab 401 yang sama. Batas laju per kunci (bawaan 300 per menit, `Integrations__ApiRequestsPerMinute`, dihitung di PostgreSQL sehingga berlaku lintas instance) → 429 dengan `Retry-After`.
- Endpoint: `/assets` (filter `q`, `status`, `categoryId`, `locationId`, `archived`, `updatedSince` untuk sinkronisasi inkremental, `page`, `pageSize` ≤100), `/assets/{id}`, `/assets/by-tag/{tag}`, `/assets/{id}/events`, `/categories`, `/locations`, `/depreciation?period=yyyy-MM-01`.
- Setiap kunci terikat ke satu organisasi; tidak bisa melihat organisasi lain. Pembuatan dan pencabutan tercatat di audit (kunci tidak pernah masuk audit). Maksimal 50 kunci aktif.

## Webhook
- Alamat harus **https dan publik**: alamat literal privat/loopback/link-local (termasuk metadata cloud 169.254.x.x), `localhost`, dan kredensial di URL ditolak saat disimpan. Pengirim memeriksa ulang IP hasil DNS **saat menyambung** (anti DNS-rebinding), tidak mengikuti redirect, batas waktu 10 detik, dan tidak membaca/menyimpan isi jawaban.
- Peristiwa: `asset.created|updated|archived|restored|checked_out|checked_in|transferred|status_changed|disposed|work_order|location_corrected|depreciation_adjusted|receipt_confirmed` (nama sama dengan linimasa aset) dan `ping` (uji). Pilih semua atau sebagian.
- Peristiwa ditulis ke antrean **dalam transaksi yang sama** dengan perubahannya (transactional outbox): tidak hilang dan tidak terkirim untuk perubahan yang dibatalkan. Isi: `id`, `type`, `occurredAt`, `data{assetId, tag, fromStatus, toStatus, reason}`. **Biaya tidak pernah disertakan.**
- Tanda tangan: header `X-Annaba-Signature: t=<unix>,v1=<hex>` dengan `v1 = HMAC-SHA256(secret, "<t>.<body>")`. Verifikasi dengan perbandingan waktu-konstan dan tolak `t` yang terlalu lama (mis. > 5 menit). Header lain: `X-Annaba-Event`, `X-Annaba-Delivery` (id unik; pakai untuk membuang duplikat, pengiriman bersifat *at-least-once*).
- Rahasia penandatangan dienkripsi di database, ditampilkan sekali, dan bisa diganti (rahasia lama langsung berhenti berlaku).
- Pengulangan: jawaban non-2xx atau gagal sambung dicoba lagi dengan jeda 1, 5, 30 menit, 2, 6, 12, 24 jam (maks 8 percobaan). Pengiriman yang menyerah menghapus isinya. Endpoint dimatikan otomatis setelah 10 pengiriman gagal berturut-turut atau bila alamatnya ternyata privat; nyalakan lagi dari layar (hitungan di-reset). Riwayat 50 terakhir terlihat per endpoint; baris dibersihkan setelah 7 hari. Beberapa instance aman (klaim `FOR UPDATE SKIP LOCKED`).
- Konfigurasi: `Integrations__WebhooksEnabled` (bawaan true), `__MaxAttempts`, `__TimeoutSeconds`, `__FailuresToDisable`, `__ApiRequestsPerMinute`. `Integrations__AllowPrivateTargets` hanya untuk dev/uji; aplikasi menolak boot di Production bila true.

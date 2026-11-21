# Catatan fitur tambahan (selesai setelah Fase 6)

Aturan perilaku fitur yang ditambahkan sesudah fase utama. Dibaca bersama PRD §6 (kebutuhan) dan `08-operations.md` (operasi).

## Lampiran (AST lampiran)
Foto dan dokumen disimpan di database (bytea) per organisasi; jenis berkas diperiksa dari isi (header), bukan dari nama/ekstensi. Satu foto sampul per asset (dijamin indeks parsial). Foto sampul tampil di daftar register. Batas ukuran dan jenis ada di `ImageInspector`/`AttachmentService`.

## Vendor, model, komponen, duplikat, bulk create (MST-004/005, AST-007/008)
- Vendor dan model: milik organisasi, diarsipkan (bukan dihapus), nama unik yang masih aktif; model terikat ke kategori dan kategorinya tidak bisa diganti setelah dipakai.
- Komponen: `ParentAssetId`, maksimal 5 tingkat, tidak boleh melingkar; asset induk tidak bisa dibuat menjadi turunannya sendiri.
- Duplikat: form asset terisi dari asset lain **tanpa nomor seri** dan status kembali "In stock".
- Bulk create: 2–100 asset sekaligus, semua berhasil atau tidak ada yang tersimpan, tiap asset dapat tag sendiri; nomor seri opsional (satu per baris, tidak boleh ganda).

## Transfer dan berita acara serah terima (CUS-003/005)
- Transfer memindahkan asset yang sedang dipegang langsung ke orang lain (dan opsional ke lokasi/pusat biaya baru) dalam **satu transaksi**: custody pertama ditutup lalu custody baru dibuka, jadi asset tidak pernah "tanpa pemegang". Izin: `assets.assign`. Tidak ada alur persetujuan tambahan; yang berwenang menyerahkan asset juga berwenang memindahkannya. Pemegang lama dan baru tercatat di riwayat, linimasa asset, dan audit.
- Setiap serah (check-out maupun transfer) mendapat nomor berita acara `BA-{tahun}-{nomor 6 digit}` dari penghitung atomik per organisasi (unik per organisasi lewat indeks). Serah yang dibuat sebelum fitur ini tidak punya nomor.
- Halaman berita acara (`/assets/receipt/{id}`) bisa dicetak dengan kolom tanda tangan. Yang boleh membaca: penerima, dan siapa pun yang punya `assets.read`. Orang lain mendapat 404.
- Penerima menekan "Konfirmasi penerimaan" sekali (idempoten), hanya selama masih memegang asset; tercatat di linimasa dan audit. Konfirmasi belum menjadi syarat apa pun (hanya bukti), dan ini bukan tanda tangan elektronik berkekuatan hukum.

## Koreksi untuk bulan yang sudah ditutup (FIN-004)
- Bulan yang sudah ditutup tidak pernah diubah. Kesalahan diperbaiki dengan **koreksi bertanda** (positif = menambah penyusutan, negatif = menarik kembali) yang dicatat di bulan berjalan dan merujuk ke bulan yang dikoreksi. Wajib ada alasan (10–500 karakter). Izin: `finance.manage`.
- Hanya untuk bulan yang sudah ditutup dan memang ada penyusutan asset itu di bulan tersebut. Total akumulasi setelah koreksi harus tetap di antara 0 dan (biaya − nilai residu).
- Koreksi tidak bisa diubah/dihapus (trigger append-only, seperti `depreciation_entries`). Akumulasi dan nilai buku asset, ringkasan keuangan, dan nilai buku saat disposal sudah memperhitungkan koreksi; ekspor CSV bulan berjalan memuat barisnya ("Adjustment of yyyy-MM").
- Run bulanan berikutnya menyesuaikan diri: bulan-bulan sisa dikecilkan agar total tidak melewati biaya − residu, dan bulan terakhir mengambil sisanya.
- Jumlah koreksi tidak ditulis di linimasa/audit (sama seperti biaya lain).

## Pemeriksaan acak dan jadwal stock opname (STK-006)
- **Sampling**: saat memulai hitungan, isi persentase 1–100. Sebagian asset dalam cakupan dipilih acak (pengacak kriptografis, minimal satu asset) dan hanya itu yang dihitung; ringkasan mencatat persentase dan jumlah asset dalam cakupan. 100 atau kosong = hitung semua. Asset dalam cakupan yang tidak terpilih **ditolak** saat dipindai (supaya tidak menjadi "tak terduga"); asset di luar cakupan tetap menjadi temuan tak terduga seperti biasa.
- **Jadwal**: ulangi tiap 1–24 bulan, dengan cakupan lokasi/kategori dan persentase sampling opsional. `MaintenanceScheduler` memulai hitungan yang jadwalnya jatuh tempo (nama "{jadwal} {tanggal}"), memajukan tanggal berikutnya (melewati periode yang terlewat), dan mengirim email ke yang punya `stocktake.manage`. Bila masih ada hitungan terbuka, jadwal menunggu (tidak menggandakan). Bila tidak ada asset dalam cakupan, jadwal maju tanpa membuat hitungan. Aman dijalankan dari beberapa instance (versi baris + satu hitungan terbuka dijamin indeks). Tombol manual: `POST /api/stocktake-schedules/run`.
- Mode offline tetap belum ada.

## Kendaraan: meter (km/jam) dan dokumen berjangka
Untuk GA: mobil operasional, kendaraan di site, genset, dan aset lain yang punya odometer/hour meter atau surat yang harus diperpanjang. Ada di tab **Meter & dokumen** pada halaman aset.
- **Meter**: catatan pertama menentukan satuannya (**Km** atau **Hours**) dan setelah itu tidak bisa diganti. Angka hanya boleh naik, maksimal satu desimal, tidak di masa depan, dan tidak lebih lama dari catatan terakhir. Angka lebih kecil hanya diterima bila dicentang "meter diganti" dengan alasan; jadwal servis per meter lalu dihitung ulang dari meter baru dengan sisa jarak yang sama. Catatan meter **append-only** (dijaga trigger database seperti `asset_events`) dan tercatat di riwayat aset serta log audit.
- **Siapa yang boleh mencatat**: pemegang aset (sopir mencatat km dari **Aset Saya**), atau yang punya `assets.update`, `maintenance.execute`, atau `maintenance.manage`. Selain itu tidak bisa melihat meter aset yang tidak dipegangnya.
- **Jadwal servis per km/jam**: jadwal tetap punya interval hari, dan bisa ditambah "atau setiap N km/jam" (`everyMeter`, `leadMeter`, `nextDueMeter`) dengan aturan **mana yang lebih dulu**. Butuh minimal satu catatan meter. Bila catatan meter mencapai `nextDueMeter - leadMeter`, perintah kerja preventif langsung dibuat (tidak menunggu penjadwal); jatuh temponya hari ini bila angkanya sudah lewat, selain itu hari ini + `leadDays`. Setelah dipicu km, hitungan hari mulai lagi dari servis itu; setelah dipicu tanggal, hitungan km mulai lagi dari angka meter saat itu. Interval yang sudah terlewat tidak menumpuk. Bila masih ada perintah kerja terbuka dari jadwal yang sama, pemicu km tidak membuat yang kedua (jadwal tetap maju).
- **Dokumen berjangka**: STNK, pajak kendaraan tahunan, uji KIR, asuransi, izin, atau dokumen lain (wajib diberi nama), dengan nomor, tanggal berakhir, dan "ingatkan N hari sebelumnya" (0–365, bawaan 30). Status: **Kedaluwarsa**, **Segera perpanjang** (masuk masa pengingat), **Berlaku**. Memperpanjang = mengubah tanggal ke yang lebih baru; tanggal lama tetap di riwayat aset. Menghapus butuh alasan dan hanya menyembunyikan (baris tetap ada). Maksimal 30 dokumen per aset. Izin ubah: `assets.update`.
- **Pengingat**: `MaintenanceScheduler` mengirim satu daftar per organisasi ke semua yang punya `assets.update` dan satu email per dokumen ke pemegang aset (bila dia bukan pengelola). Setiap tanggal berakhir diingatkan **sekali**; memperpanjang ke tanggal baru memicu pengingat baru. Tombol manual: `POST /api/renewals/remind`.
- **Tempat melihat**: halaman **Dokumen perlu diperpanjang** (menu **Kendaraan → Dokumen & Masa Berlaku**, `/assets/renewals`), sorotan di dasbor (kedaluwarsa / segera perpanjang, dan untuk pemegang: dokumen pada asetnya), kolom di **Aset Saya**, dan laporan **Dokumen perlu diperpanjang** (+ CSV).
- **Belum ada**: GPS/telematika (angka meter diisi manual atau impor) dan jadwal per meter untuk alat berat dengan banyak meter. BBM ada di bagian berikut; pemesanan kendaraan pool ada di aplikasi helpdesk GA. Teks yang dibuat server (deskripsi perintah kerja, kolom dokumen di laporan/CSV) masih berbahasa Inggris seperti teks server lainnya.

## Pemesanan kendaraan pool: di aplikasi helpdesk GA
Pemesanan mobil pool (permintaan, persetujuan, jadwal) **tidak** dibuat di Annaba Asset: itu bagian aplikasi helpdesk GA. Annaba Asset tetap menjadi catatan kendaraannya (meter, servis, dokumen, BBM). Belum ada integrasi; bila helpdesk ingin mengirim km perjalanan, angka itu bisa dikirim ke `POST /api/assets/{id}/meter` (`{ "value": 58010, "note": "Trip end · …" }`) sehingga jadwal servis per km tetap terpicu. Endpoint ini memakai sesi pengguna yang berhak (pemegang kendaraan, atau yang punya `assets.update`, `maintenance.execute`, atau `maintenance.manage`); API key integrasi (`/api/integration/v1`) saat ini hanya-baca, jadi menulis meter dari sistem lain butuh scope tulis baru bila nanti diperlukan.

## BBM (bahan bakar)
Panel **BBM** di tab **Meter & dokumen** pada halaman aset (muncul untuk kendaraan yang meternya Km), tombol **Catat BBM** di **Aset Saya** untuk pemegang kendaraan, dan semua pengisian di **Kendaraan → Catatan BBM** (`/assets/fuel`).
- **Isi**: tanggal, liter (maks. 2 desimal), jumlah dibayar + mata uang (bawaan IDR; "309.400" dibaca tiga ratus sembilan ribu empat ratus), odometer di SPBU, nama SPBU, catatan, dan foto/PDF **struk** (opsional, ditambahkan sesudahnya). Hanya untuk aset yang meternya Km.
- **Siapa yang boleh mencatat**: pemegang kendaraan (sopir), atau yang punya `assets.update`, `assets.assign`, `maintenance.execute`, atau `maintenance.manage` (GA mencatat pengisian mobil pool dari struk). Mereka juga bisa melihat catatan BBM kendaraan itu; selebihnya butuh `assets.read`. Daftar semua pengisian butuh `assets.read`.
- **Biaya**: jumlah dibayar disembunyikan dari JSON bagi yang tidak punya `assets.view_cost`, sama seperti biaya lain (sopir bisa mengisi tapi tidak melihatnya kembali).
- **Odometer**: harus berada di antara pengisian sebelum dan sesudahnya (dikunci per kendaraan), jadi struk lama boleh dicatat belakangan. Pengisian **hari ini** dengan odometer di atas catatan meter terakhir juga dicatat sebagai catatan meter lewat `AssetMeterService`, sehingga servis per km langsung memicu perintah kerja bila sudah waktunya.
- **Km/liter**: metode isi penuh ke isi penuh. Per pengisian = km sejak pengisian sebelumnya ÷ liter pengisian ini; per kendaraan/periode = (odometer tertinggi − terendah) ÷ liter semua pengisian setelah yang terendah.
- **Koreksi**: catatan tidak diedit. Yang salah **dibatalkan** dengan alasan (`assets.update`), tetap terlihat bertanda batal dan tidak dihitung.
- **Struk**: diperiksa seperti lampiran lain (jenis dari isi berkas, foto ≤ 5 MB, PDF ≤ 10 MB) dan disimpan di `asset_attachments` dengan jenis **Receipt**: tidak dihitung dalam batas 30 berkas per aset, tidak tampil di tab Berkas, tidak bisa jadi sampul, dan tidak bisa dihapus lewat `/api/files`. Dibuka lewat `/api/fuel/{id}/receipt` oleh yang boleh melihat catatan BBM kendaraan itu.
- **Laporan**: **BBM per kendaraan** di Laporan (+ CSV): jumlah pengisian, liter, km tempuh, km/liter; untuk yang punya `assets.view_cost` juga mata uang, jumlah, dan biaya per km.
- **Riwayat & audit**: `fuel_added`, `fuel_voided` di riwayat aset; `asset.fuel_add`, `asset.fuel_receipt`, `asset.fuel_void` di log audit.
- **API**: `GET/POST /api/assets/{id}/fuel`, `POST /api/fuel/{id}/receipt?name=…` (isi berkas mentah), `GET /api/fuel/{id}/receipt`, `POST /api/fuel/{id}/void`, `GET /api/fuel?assetId&from&to` (`assets.read`).
- **Belum ada**: kartu BBM/voucher, impor dari tagihan SPBU, deteksi anomali (km/liter tiba-tiba turun), dan BBM untuk alat dengan hour meter (genset, alat berat).

## Stok ATK & APD (barang habis pakai)
Menu **Stok barang** (`/stock`), langsung di sidebar (terpisah dari grup Aset). Untuk barang yang dihitung **per jumlah**, bukan per unit: ATK, APD untuk pekerja, perlengkapan mess, bahan kebersihan.
- **Aset atau stok?** Aset = dicatat satu per satu, punya tag/QR, dipinjamkan lalu dikembalikan, disusutkan (laptop, mobil, genset, *full body harness* yang wajib diinspeksi). Stok = habis pakai atau diberikan tanpa kembali (pulpen, kertas, helm dan sarung tangan untuk pekerja, masker, sabun). 100 pulpen = **1 barang stok berjumlah 100**, bukan 100 aset; jumlah aset, analitik aset, stock opname per tag, dan penyusutan tidak berubah. Halaman Kategori memberi petunjuk ini.
- **Barang**: kode unik per organisasi (huruf besar), nama, **kelompok** (pilih dari ATK, APD, Mess, Kebersihan, Pantry, kelompok yang sudah dipakai, atau tambah baru), satuan, dan **batas minimum**. Barang hanya bisa diarsipkan bila stoknya habis.
- **Jumlah per lokasi** (lokasi yang sama dengan aset). Berubah hanya lewat pergerakan: **Terima** (dengan surat jalan/PO dan harga opsional), **Serahkan** ke orang (APD per pekerja) dan/atau **pusat biaya** (pemakaian departemen), **Pindahkan** antarlokasi, dan **Koreksi hitung** (isi jumlah hasil hitung fisik, selisih dicatat dengan alasan). Tidak bisa melebihi stok di lokasi itu; stok **tidak pernah minus** (dijaga constraint database). Pergerakan satu barang diproses satu per satu (baris barang dikunci), jadi dua penyerahan bersamaan tidak bisa mengambil lebih dari yang ada.
- **Riwayat stok append-only**: pergerakan tidak bisa diubah atau dihapus (trigger database); kesalahan diperbaiki dengan pergerakan baru.
- **Biaya**: harga rata-rata bergerak (moving average) dari penerimaan yang diberi harga; pengeluaran dan koreksi dinilai dengan rata-rata itu. Nilai persediaan dan biaya pemakaian hanya tampil untuk yang punya `assets.view_cost` (juga di laporan/CSV); yang tidak punya izin itu juga tidak bisa mengisi harga. Tidak ada penyusutan; pencatatan akuntansinya (persediaan atau langsung beban) mengikuti kebijakan klien.
- **Stok menipis**: bila total semua lokasi turun di bawah batas minimum, yang punya `assets.assign` diberi tahu lewat email **sekali**; status kembali normal (dan bisa diingatkan lagi) setelah stok terisi. Terlihat di dasbor, tab **Menipis**, dan kolom status.
- **Izin** (memakai izin aset yang sudah ada, jadi peran yang ada langsung bisa): lihat `assets.read`; barang `asset_master.manage`; terima, serahkan, pindahkan `assets.assign`; koreksi hitung `stocktake.manage`; biaya `assets.view_cost`.
- **Untuk karyawan**: **Aset Saya** menampilkan "Barang yang Anda terima" (APD dan perlengkapan yang diserahkan kepadanya), tanpa biaya. Berguna sebagai catatan APD per pekerja untuk K3.
- **Laporan** (+ CSV): **Sisa stok** (per barang per lokasi, total, batas minimum, menipis, nilai) dan **Stok yang dikeluarkan** (kapan, apa, berapa, kepada siapa, pusat biaya, biaya).
- **Belum ada**: permintaan ATK oleh karyawan (lewat helpdesk GA), pembelian ulang otomatis/PO, harga per pemasok, barcode untuk stok, dan stock opname stok terjadwal (koreksi hitung dilakukan per barang per lokasi).

## Yang sengaja belum dibuat
API key/webhook/integrasi ERP (belum ada sistem tujuan), mode offline, penyusutan fiskal. Lihat `progress-report.md`.

## Penyusutan fiskal (pajak)
- Dihitung, **tidak disimpan** bulan demi bulan, dari golongan pajak per asset (`FiscalGroup`) dan metode (`FiscalMethod`) yang diatur di tab Keuangan asset (izin `finance.manage`). Tidak mengubah penyusutan komersial.
- Aturan (PMK-96/PMK.03/2009, **indikatif**): Golongan 1 = 4 tahun, 2 = 8, 3 = 16, 4 = 20; bangunan permanen 20 tahun, tidak permanen 10 tahun; tanpa nilai residu. Garis lurus membagi biaya rata per bulan. Saldo menurun memakai dua kali tarif garis lurus (50%, 25%, 12,5%, 10%) atas saldo awal tahun, dibagi 12 bulan; tahun terakhir mengambil sisa. Bangunan hanya garis lurus. Total selalu tepat sama dengan biaya (selisih pembulatan di bulan terakhir).
- Mulai dari bulan mulai-dipakai (kebijakan komersial) atau, bila belum ada, bulan tanggal perolehan.
- Laporan `/finance/fiscal` (+ CSV): per tahun, penyusutan pajak, nilai buku pajak, penyusutan komersial yang dibukukan pada tahun itu (termasuk koreksi), dan selisihnya per mata uang. **Konfirmasikan dengan konsultan pajak sebelum dipakai untuk pelaporan**; konvensi seperti prorata bulan pertama dan penggantian ke garis lurus tidak dimodelkan.

## Analitik per modul dan dasbor
- Endpoint `/api/analytics/{register|custody|stocktake|maintenance|finance}` (izin modul masing-masing) dan `/api/analytics/overview` (semua orang yang masuk; hanya bagian yang boleh dibaca ditampilkan, ditambah "milik saya"). Halaman: **Analitik aset** (tab Register/Custody/Stocktake), **Analitik pemeliharaan**, **Analitik keuangan**, masing-masing di menu grupnya.
- Semua angka dihitung langsung dari data (tidak disimpan), 12 bulan terakhir. Biaya hanya muncul bila pemanggil punya \`assets.view_cost\` (register, pemeliharaan). **Keuangan**: seluruh endpoint keuangan (analitik, laporan fiskal, penyusutan) dibuka oleh \`finance.read\` dan menampilkan biaya; semua peran bawaan yang punya \`finance.read\` juga punya \`assets.view_cost\`. Bila peran khusus perlu \`finance.read\` tanpa biaya, kebijakan ini harus diubah dulu.
- Dasbor tidak menampilkan informasi pengguna/keamanan; analitik pengguna tetap di Identity & Access → Overview.

## Pemindaian offline (stocktake)
- Halaman hitungan yang sudah terbuka tetap bisa memindai tanpa jaringan: pindaian disimpan di perangkat (kunci per pengguna dan per hitungan; hanya tag, hasil, lokasi, catatan), dikirim berurutan saat koneksi kembali (otomatis, tiap 15 dtk, atau "Kirim sekarang"). Pindaian yang ditolak server tersimpan dengan alasannya. Server memakai waktu pindai asli (dibatasi antara mulai hitungan dan sekarang) dan **tidak menimpa** hitungan yang lebih baru; "hilang" bawaan dari *finish counting* bukan pengamatan nyata sehingga pindaian susulan tetap menjadikannya ditemukan; pengiriman ulang yang sama tidak menghapus resolusi.
- Tidak ada cache halaman (kebijakan service worker: tidak menyimpan HTML/API). Memuat ulang halaman saat offline tidak berfungsi.

## Hasil tinjauan keamanan internal (2026-11-09) dan perbaikannya
Satu tinjauan terpisah atas kode baru menemukan dan memperbaiki: luapan angka pada analitik biaya (500), cakupan API key yang melebihi izin pembuatnya, pengalihan webhook tanpa konfirmasi kata sandi, pindaian susulan yang hilang setelah *finish counting*, retry yang menghapus resolusi, pemindahan lokasi/pusat biaya lewat transfer tanpa \`assets.update\`, laporan fiskal untuk asset yang sudah dilepas, tren nilai buku yang memasukkan asset non-aktif, koreksi ganda serentak, pengaktifan ulang endpoint webhook oleh pengirim, peristiwa hilang saat endpoint dijeda, dan rentang alamat cadangan (NAT64/6to4/Teredo, dokumentasi) pada filter SSRF. Semua punya tes regresi. Run penyusutan yang bersamaan dengan koreksi kini dijaga kunci (lihat tinjauan eksternal di bawah).

## Tinjauan eksternal (ChatGPT, 2026-11-09) dan hasilnya
Setiap temuan diperiksa terhadap kode sebelum diperbaiki; semua yang terbukti punya tes regresi di `ReviewFindingsTests`.
- **Integritas keuangan**: run penyusutan, tutup periode, koreksi, dan persetujuan disposal kini bergantian lewat satu kunci per organisasi (`pg_advisory_xact_lock`) dan membaca data di dalam transaksi yang sama; bulan yang sudah ditutup dan dilewati tidak dihitung sebagai "diproses"; aturan run per asset diperbaiki. Menutup celah "run bersamaan dengan koreksi melewati batas biaya−residu".
- **Total lintas mata uang**: total penyusutan dan ringkasan periode dijumlah **per mata uang**, tidak lagi dijumlah menjadi satu angka bila mata uangnya campur (UI menampilkan satu baris per mata uang).
- **Ekspor tidak pernah terpotong diam-diam**: CSV laporan (batas 100.000 baris), register, stocktake, penyusutan, dan fiskal sekarang lengkap atau **ditolak** dengan pesan agar menyempit; tidak ada file yang tampak lengkap padahal terpotong.
- **Laporan pergerakan** memuat transfer ("transferred").
- **Deploy dan pemulihan** (sebagian): `/health/ready`, langkah `--migrate`, `deploy/restore-drill.sh` (dicoba lokal), interval backup bawaan 6 jam, dan panduan salinan di luar VPS. **Belum terbukti**: restore dan RTO di VPS sungguhan, build image Docker.
- **Audit dependensi**: `npm audit --omit=dev` melaporkan celah pada `postcss` (dibawa Next.js); dipaksa ke `^8.5.32` lewat `overrides` di `package.json`, hasil 0 celah. Jalur serangan aslinya rendah (postcss hanya memproses CSS milik kita saat build, bukan masukan pengguna).

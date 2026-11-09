# Demo untuk pengguna: persiapan, alur presentasi, kekuatan, dan manfaat

Dokumen kerja untuk presentasi Annaba Asset ke calon pengguna (manajemen, keuangan, operasional, auditor). Tangkapan layar di folder `demo/` berasal dari data demo yang dibuat skrip di bawah.

## 1. Menyiapkan data demo di produksi

Data demo dibuat lewat API biasa oleh `scripts/seed-demo.mjs` (tidak menyentuh database langsung), jadi semua aturan, izin, audit, dan penomoran tag ikut berlaku.

**Yang dibuat (≈ 80 aset di perusahaan fiktif "PT Maju Bersama")**: 7 kategori (laptop, jaringan, kendaraan, mesin produksi, furnitur, peralatan kantor, bangunan) dengan kolom khusus; lokasi bertingkat (kantor pusat, gudang, pabrik dan lini); 5 pusat biaya; 5 vendor; model; aset dengan biaya, tanggal perolehan 1–4 tahun ke belakang, garansi, nomor seri, dan komponen (spindle dan panel kontrol sebagai bagian mesin CNC); 18 serah-terima dan satu pemindahan; kebijakan penyusutan komersial dan golongan fiskal; run penyusutan sampai bulan ini dengan **±45 bulan yang sudah ditutup** dan satu koreksi bertanda; perintah kerja (terbuka, berjalan, selesai dengan biaya) dan 3 jadwal servis; satu stock opname selesai dengan selisih yang diselesaikan, satu pemeriksaan acak 40% yang sedang berjalan, dan satu jadwal triwulanan; satu pelepasan menunggu persetujuan orang kedua; satu contoh API key (sudah dicabut).

**Cara menjalankan (di komputer Anda, bukan di server):**
```bash
DEMO_BASE_URL=https://asset.annabadigital.io DEMO_EMAIL=<email-admin> DEMO_PASSWORD='<kata-sandi>' node scripts/seed-demo.mjs
```
- Pakai Super Admin. **Nonaktifkan MFA admin itu selama skrip berjalan** (skrip tidak bisa mengetik kode), lalu aktifkan lagi.
- Skrip menolak jalan dua kali (ia mencari kategori "Laptop & Komputer"); `DEMO_FORCE=1` menambah lagi.
- Kata sandi hanya dikirim ke endpoint masuk dan konfirmasi ulang. Waktu jalan ± 1–2 menit.
- **Aset tidak bisa dihapus** (hanya diarsipkan). Karena itu jalankan di **organisasi demo terpisah** (Administrasi → Tenants), atau sebelum data sungguhan dimasukkan. Menyingkirkan data demo dari organisasi yang sama berarti memulihkan backup sebelum seeding.
- Opsional, supaya grafik "per bulan" tidak satu batang tinggi: jalankan `scripts/demo-backdate.sql` di terminal database Coolify. Ia hanya menggeser tanggal pembuatan/serah-terima/perintah kerja; jejak audit dan angka penyusutan tidak berubah.
- Ulang tangkapan layar: `node scripts/capture-demo.mjs` (butuh instans yang sudah terisi).

**Akun untuk peragaan peran** (undang lewat Pengguna → Tambah pengguna, butuh SMTP): satu *Asset Manager*, satu *Asset Custodian*, satu *Finance Controller*, satu *User* biasa. Dengan itu "pemohon tidak bisa menyetujui sendiri" dan "biaya tidak terlihat tanpa izin" bisa diperagakan hidup.

**Seeder tidak membuat karyawan.** Pengguna hanya bisa dibuat lewat undangan email (admin tidak pernah mengisi password), jadi seeder hanya menyerahkan aset ke akun yang menjalankannya: **5 laptop** bila organisasi hanya berisi satu orang, sisanya menyebar bila sudah ada rekan yang aktif. Laptop diberi nama model dan nomor ("Dell Latitude 5440 #27"), tidak memakai nama orang. Alur **Transfer** dan kolom "Dipegang oleh" yang beragam paling baik diperagakan setelah Anda mengundang 2–3 rekan sungguhan sebelum presentasi.

## 2. Alur presentasi (±40 menit)

Cerita satu kalimat: **"Dari aset dibeli sampai dilepas, semua tercatat, terkendali, dan terlihat nilainya."** Tiap bagian: *tunjukkan → katakan → momen "wow"*.

| # | Menit | Tunjukkan | Katakan | Momen "wow" / hati-hati |
|---|---|---|---|---|
| 0 | 2 | Slide/lisan | Aset ada di Excel, label hilang, tidak ada yang tahu siapa pegang apa, nilai buku tidak jelas saat audit | Tanyakan: "Berapa lama stock opname terakhir? Berapa selisihnya?" Catat jawabannya; itu tolok ukur pilot |
| 1 | 3 | **Dasbor** ![](demo/01-dashboard.png) | Sapaan + "yang perlu perhatian" (tanda terima belum dikonfirmasi, garansi mau habis, work order terlambat); kartu per modul | Semua angka langsung dari data, tidak ada laporan manual |
| 2 | 4 | **Register** ![](demo/02-register.png): cari "laptop", filter status, buka satu aset, kolom khusus per kategori, komponen (Mesin CNC → Spindle), cetak **label QR** | Satu nomor tag unik per aset (IT-2026-000123), foto/dokumen terlampir, vendor dan model | Pindai QR dari ponsel membuka aset. Impor CSV: periksa dulu, baru simpan |
| 3 | 5 | **Custody**: serahkan laptop ke karyawan → email ke karyawan → **berita acara** tercetak dengan nomor BA-… → karyawan menekan "Konfirmasi penerimaan" di Aset Saya → **Pindah tangan** ke orang lain | Setiap serah punya bukti; satu pemegang aktif per aset dijamin oleh database | Tunjukkan karyawan login → "Aset Saya" hanya berisi miliknya |
| 3b | 2 | **Permintaan** (sebagai User biasa): minta laptop baru; sebagai Manager: setujui. Coba setujui permintaan sendiri | Pemisahan tugas bawaan | Sistem menolak persetujuan sendiri |
| 4 | 5 | **Stock opname** ![](demo/09-stocktakes.png): mulai hitungan lokasi kantor pusat, pindai beberapa tag, **matikan WiFi** laptop → pindai lagi → nyalakan → terkirim otomatis; selesaikan hitungan → selisih (hilang, ditemukan di tempat lain, rusak) → selesaikan satu per satu → tutup | Daftar dibekukan saat mulai; tak ada "pindah tiang gawang"; pemeriksaan acak 40% dan jadwal triwulan otomatis | Offline (pindaian disimpan di perangkat). Akurasi 92,4% tampil di analitik |
| 5 | 4 | **Pemeliharaan**: work order → mulai → centang checklist → biaya (suku cadang, tenaga) → selesai; jadwal servis 90 hari; analitik pemeliharaan ![](demo/06-maintenance-analytics.png) | Preventif vs korektif, aset yang paling sering diperbaiki | Status aset ikut berubah otomatis (masuk/keluar pemeliharaan) |
| 6 | 6 | **Keuangan**: kebijakan penyusutan satu aset, **Run penyusutan**, bulan lalu **sudah tertutup** (coba ubah → ditolak), **koreksi bertanda** di bulan berjalan, tab **Fiskal** (golongan pajak) lalu halaman **Penyusutan fiskal** ![](demo/08-fiscal.png), **pelepasan** perlu orang kedua | Komersial dan fiskal berdampingan dengan selisihnya; bulan tertutup tidak pernah diubah, kesalahan dikoreksi dengan jejak | Tunjukkan baris koreksi dengan alasan dan penulisnya |
| 7 | 3 | **Analitik** ![](demo/03-analytics-register.png) ![](demo/07-finance-analytics.png) | Usia aset, garansi, utilisasi, biaya per kategori, nilai buku per bulan | Tab per modul; angka biaya hilang untuk peran tanpa izin |
| 8 | 3 | **Keamanan & audit**: Log audit, matriks izin, MFA, kebijakan sesi, organisasi terpisah | Siapa melakukan apa, kapan, dari mana; tidak bisa diubah/dihapus bahkan lewat SQL | Coba menghapus baris log lewat SQL (di sesi terpisah): ditolak oleh database |
| 9 | 2 | **Integrasi** ![](demo/10-integrations.png): buat API key baca-saja, panggil dengan curl; webhook + "Kirim uji" | Terhubung ke BI/ERP/helpdesk tanpa kunci mati vendor | Kunci hanya ditampilkan sekali; webhook bertanda tangan |
| 10 | 2 | Slide penutup | Pilot 4–6 minggu di satu lokasi, ukur ulang tolok ukur dari langkah 0 | Minta satu nama penanggung jawab dan satu lokasi |

**Tips peragaan:** buka dua jendela (admin dan karyawan) berdampingan; siapkan satu aset "siap diserahkan" dan satu "siap dilepas"; jalankan seeder dan `demo-backdate.sql` **sehari sebelumnya**; siapkan rekaman layar sebagai cadangan; bahasa antarmuka bisa diganti Indonesia/Inggris di Pengaturan.

## 3. Kekuatan dibanding alternatif

Perbandingan per **kategori solusi** (bukan klaim tentang produk bernama; fitur dan harga produk berubah, **verifikasi sebelum presentasi** bila nama produk disebut).

| Kemampuan | Spreadsheet | Aplikasi aset ringan (open-source/SaaS kecil) | Suite EAM enterprise | **Annaba Asset** |
|---|---|---|---|---|
| Register + label QR + serah-terima | Manual | Ya | Ya | **Ya**, berita acara bernomor + konfirmasi penerima |
| Stock opname dengan pembekuan, selisih, rekonsiliasi | Tidak | Sebagian | Ya | **Ya**, plus sampling, jadwal otomatis, pindai offline |
| Pemeliharaan (work order, jadwal preventif, biaya) | Tidak | Terbatas | **Sangat lengkap** | Ya (inti), belum SLA/rencana tenaga kerja rumit |
| Penyusutan komersial + periode tertutup + koreksi | Manual | Biasanya dasar | Ya (sering di modul ERP/keuangan) | **Ya**, bulan terkunci, koreksi bertanda, pelepasan dua orang |
| Penyusutan **fiskal** golongan pajak Indonesia | Manual | Jarang | Konfigurasi proyek | **Ya** (golongan 1–4, bangunan), indikatif |
| Bahasa Indonesia + konteks lokal (IDR, berita acara) | — | Bervariasi | Bisa, lewat implementasi | **Bawaan** |
| Jejak audit tak dapat diubah, pemisahan tugas | Tidak | Terbatas | Ya | **Ya** (dijaga di database) |
| Biaya disembunyikan menurut izin | Tidak | Terbatas | Ya | **Ya** (tabel, ekspor, email, webhook, API) |
| Analitik per modul langsung | Manual | Dasar | Ya (sering modul terpisah) | **Ya**, tanpa BI tambahan |
| Integrasi terbuka (API baca-saja, webhook bertanda tangan) | — | Bervariasi | Ya | **Ya**, tanpa biaya modul |
| Data di server sendiri, tanpa biaya per aset/pengguna | Ya | Bervariasi | Tidak umum | **Ya** (biaya = hosting) |
| Waktu implementasi | Instan tapi rapuh | Hari | Bulan–tahun | **Hari–minggu** |

**Keunggulan yang paling bisa dipertanggungjawabkan:**
1. **Satu sistem sampai ke keuangan.** Aset, custody, pemeliharaan, penyusutan komersial dan fiskal, serta pelepasan dalam satu data. Tidak ada ekspor-impor antar alat.
2. **Kontrol internal yang dibangun ke dalam**, bukan dokumen SOP: bulan tertutup tidak bisa ditulis, koreksi bertanda dengan alasan, pelepasan perlu orang kedua, pemohon tidak bisa menyetujui permintaannya sendiri, log audit dan timeline tidak bisa diubah oleh SQL biasa.
3. **Dibuat untuk konteks Indonesia**: IDR, antarmuka Indonesia/Inggris, berita acara serah-terima, golongan fiskal PMK-96/2009, stock opname.
4. **Praktis di lapangan**: pindai USB/ketik/kamera, **offline**, pemeriksaan acak, jadwal otomatis, label QR.
5. **Privasi biaya**: biaya tak muncul di tabel, ekspor, email, webhook, atau API tanpa izin khusus.
6. **Terbuka dan tidak mengunci**: CSV impor/ekspor, API baca-saja, webhook; data milik Anda di database sendiri.
7. **Ringan dan cepat** (terukur 100.000 aset: daftar 21 ms, pencarian 27 ms; 60 pengguna serentak tanpa error server).
8. **Biaya kepemilikan**: tanpa lisensi per aset/pengguna; yang dibayar hanya server dan pemeliharaan.

## 4. Manfaat per peran

| Peran | Yang didapat | Cara mengukur di pilot |
|---|---|---|
| **Direktur/CFO** | Nilai buku dan penyusutan real-time, laba/rugi pelepasan, bulan yang terkunci, dasbor | Waktu menutup bulan aset; jumlah koreksi manual |
| **Auditor/Kepatuhan** | Jejak audit tak dapat diubah, pemisahan tugas, berita acara bernomor, laporan CSV | Jam audit aset; temuan selisih |
| **Manajer aset/GA** | Tahu lokasi dan pemegang tiap aset, stock opname lebih cepat dan terjadwal, garansi tidak terlewat | Durasi dan akurasi stock opname; aset hilang |
| **Operasional/Pemeliharaan** | Jadwal preventif otomatis, riwayat dan biaya perbaikan per aset, aset yang paling sering rusak | Rasio preventif vs korektif; waktu selesai rata-rata |
| **Karyawan** | "Aset Saya", konfirmasi penerimaan, ajukan permintaan/laporan kerusakan sendiri | Waktu proses permintaan |
| **TI** | Integrasi API/webhook, SSO/MFA, izin per peran, organisasi terpisah, backup dan pemulihan terdokumentasi | Waktu integrasi ke sistem lain |

Jangan menjanjikan angka penghematan tertentu sebelum pilot; ukur tolok ukur dari langkah 0 sebelum dan sesudah.

## 5. Batasan yang harus disampaikan jujur

Menyebutnya di depan membangun kepercayaan dan menghindari janji berlebihan.
- **Belum ada aplikasi mobile native**; pindai lewat browser (kamera ponsel dan scanner USB teruji; kamera di ponsel nyata belum). Offline hanya untuk pindai stock opname.
- **Tidak ada**: pengadaan/PO, manajemen lisensi perangkat lunak, persediaan suku cadang, IoT/GPS, pemeliharaan prediktif, integrasi ERP bawaan (tersedia API baca-saja dan webhook). **RFID**: baru tahap 0 (kode tag dipasangkan ke aset, dicari di Register, dan dihitung massal dari daftar pembaca genggam). Belum ada pembaca tetap, pelacakan "terakhir terlihat", atau peringatan pintu; jangan menjanjikan pelacakan waktu nyata.
- Penyusutan fiskal **indikatif** (tanpa prorata bulan pertama dan penggantian ke garis lurus); aturan akuntansi/pajak harus divalidasi akuntan/konsultan pajak klien.
- Baru diuji di lingkungan pengembangan (Chromium, PostgreSQL lokal); **belum ada uji penetrasi pihak ketiga, uji beban di server nyata, dan sertifikasi** (ISO 27001, SOC 2). Pilot di staging dulu.
- Untuk operasi MRO sangat besar (ribuan teknisi, SLA kompleks, pemeliharaan prediktif) suite EAM enterprise lebih tepat; Annaba Asset menargetkan perusahaan menengah yang butuh kontrol dan penyusutan tanpa proyek implementasi besar.

## 6. Pertanyaan yang sering muncul

- **Data kami aman?** Data di server Anda; peran dan izin per endpoint, MFA, sesi berbatas, audit tak dapat diubah, biaya tersembunyi menurut izin, backup harian. Belum ada uji penetrasi pihak ketiga; rencanakan sebelum produksi penuh.
- **Bisa impor dari Excel?** Ya, CSV dengan pemeriksaan dulu (dry-run) sebelum disimpan.
- **Bagaimana kalau internet putus saat stock opname?** Pindaian disimpan di perangkat dan dikirim berurutan saat tersambung; hitungan yang lebih baru tidak tertimpa.
- **Bisa terhubung ke ERP/akuntansi kami?** Ekspor CSV penyusutan, API baca-saja, dan webhook; integrasi penuh ke ERP tertentu adalah pekerjaan terpisah.
- **Berapa lama pilot?** 4–6 minggu satu lokasi; tolok ukur: durasi dan akurasi stock opname, aset tanpa pemegang, waktu tutup bulan.

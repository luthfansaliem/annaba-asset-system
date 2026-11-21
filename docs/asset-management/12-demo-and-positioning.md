# Demo untuk pengguna: persiapan, alur presentasi, kekuatan, dan manfaat

Dokumen kerja untuk presentasi Annaba Asset ke calon pengguna (manajemen, keuangan, operasional, auditor). Tangkapan layar di folder `demo/` berasal dari data demo yang dibuat skrip di bawah.

## 1. Menyiapkan data demo

Data demo dibuat dalam dua langkah, keduanya lewat jalur resmi aplikasi (aturan, izin, audit, dan penomoran tag ikut berlaku):
1. **Akun demo per peran**: `dotnet AnnabaAsset.Api.dll --seed-demo-users` (`api/src/AnnabaAsset.Api/DemoUsers.cs`) membuat 15 orang fiktif dengan satu kata sandi bersama dari variabel `DEMO_USERS_PASSWORD`. Perintah baris-perintah, bukan endpoint HTTP; akun yang sudah ada dibiarkan.
2. **Isi data**: `scripts/seed-demo.mjs` masuk sebagai admin **dan sebagai tiap akun demo** lewat API biasa, sehingga permintaan, persetujuan, konfirmasi, dan pekerjaan teknisi benar-benar dilakukan oleh orang yang berbeda.

**Yang dibuat (perusahaan fiktif "PT Maju Bersama")**
- **Register**: 7 kategori dengan kolom khusus; lokasi bertingkat (kantor pusat, gudang, pabrik dan lini, cabang Surabaya); 6 pusat biaya; 5 vendor (+1 diarsipkan); 11 model; ±84 aset dengan biaya, tanggal perolehan 1–4 tahun ke belakang, garansi (5 berakhir dalam 30 hari), nomor seri, komponen (spindle dan panel kontrol pada mesin CNC), 1 aset diarsipkan; faktur & kartu garansi PDF di 7 aset; kode RFID di 18 aset.
- **Custody**: 25 serah-terima ke 15 orang dengan berita acara; 19 sudah dikonfirmasi penerima, sisanya belum (Fajar, Rudi, dan proyektor milik admin); satu pemindahan tangan; dua pengembalian; satu pinjaman terlambat (lewat `demo-backdate.sql`).
- **Permintaan**: permintaan perlengkapan menunggu / disetujui / dipenuhi / ditolak / dibatalkan; laporan rusak dan hilang; satu permintaan Manajer Aset sendiri (untuk peragaan "tidak bisa menyetujui permintaan sendiri").
- **Pemeliharaan**: 13 perintah kerja (terbuka, ditugaskan, dikerjakan, terlambat, selesai dengan biaya, ditutup, dibatalkan, satu preventif tepat waktu) dikerjakan oleh teknisi; 5 jadwal servis.
- **Stock opname**: satu selesai dengan selisih yang diselesaikan, satu pemeriksaan acak 40% sedang berjalan (dihitung kustodian), dua jadwal.
- **Keuangan**: kebijakan penyusutan komersial dan golongan fiskal; run sampai bulan ini dengan **±45 bulan tertutup**; dua koreksi bertanda; pelepasan **disetujui** (dijual), **ditolak**, dan **dua menunggu** orang kedua — semuanya oleh Kontroler Keuangan, bukan pemohon.
- **Identitas & akses**: peran kustom "Auditor Eksternal (baca saja)"; permintaan akses menunggu/disetujui/ditolak; tinjauan akses berjalan (sebagian diputuskan, satu peran dicabut) dan jadwal 90 hari; 2 undangan menunggu + 1 dicabut; satu permintaan penutupan akun; satu akun ditangguhkan, satu dinonaktifkan (offboarding, aset sudah kembali), satu terkunci sementara karena salah kata sandi (peristiwa keamanan); organisasi kedua (bila Anda admin platform).
- **Integrasi**: API key baca-saja aktif + satu dicabut; webhook contoh (nonaktif, jadi tidak ada yang terkirim sampai Anda menekan "Kirim uji" ke alamat Anda sendiri).

### Di laptop sendiri (paling aman untuk presentasi)
```bash
npm run db:up
bash scripts/demo-local.sh          # ± 3–4 menit; database terpisah "annaba_asset_demo", database dev biasa tidak disentuh
bash scripts/demo-local.sh stop     # setelah selesai
```
Skrip membangun ulang semuanya dari nol (akun, data, `demo-backdate.sql`), menyalakan API (:5080) dan UI (:3000), dan mereset penghitung login supaya Anda bisa langsung masuk. Kata sandi akun demo lokal ada di kepala `scripts/demo-local.sh`; Super Admin `sarah.wijaya@annabadigital.io` memakai kata sandi dev di `api/README.md`.

### Di server (Coolify)
Jalankan di **organisasi demo terpisah** (Administrasi → Organisasi) atau di database tanpa data sungguhan: akun demo memakai kata sandi yang diketahui, dan aset tidak bisa dihapus (hanya diarsipkan).
1. Terminal kontainer **api** di Coolify: `DEMO_USERS_PASSWORD='<min. 12 karakter>' DEMO_TENANT=<slug-organisasi-demo> dotnet AnnabaAsset.Api.dll --seed-demo-users`
2. Di komputer Anda:
```bash
DEMO_BASE_URL=https://asset.annabadigital.io DEMO_EMAIL=<email-super-admin-organisasi-demo> DEMO_PASSWORD='<kata-sandi>' DEMO_USERS_PASSWORD='<sama dengan langkah 1>' node scripts/seed-demo.mjs
```
3. Opsional: `scripts/demo-backdate.sql` di terminal database Coolify (grafik per bulan, pinjaman terlambat, WO selesai 30 hari terakhir, kurva pertumbuhan pengguna). Hanya menggeser kolom tanggal; jejak audit dan angka penyusutan tidak berubah. **Jangan** di database berisi data sungguhan.
- Super Admin yang menjalankan skrip: **MFA dimatikan sementara** (skrip tidak bisa mengetik kode), aktifkan lagi setelahnya.
- Alamat akun demo memakai domain `demo.annabadigital.io` (ubah dengan `DEMO_EMAIL_DOMAIN`, di kedua langkah). Alamat ini tidak menerima email; notifikasi email akun demo dimatikan, tetapi undangan/peringatan tertentu tetap dicoba dikirim dan akan memantul.
- Skrip login sebagai ±15 orang plus 5 percobaan salah dari satu IP, sehingga **batas login per IP (20 per 5 menit) habis**: tunggu 5 menit sebelum login untuk presentasi (skrip lokal mereset ini otomatis).
- Skrip menolak jalan dua kali (mencari kategori "Laptop & Komputer"); `DEMO_FORCE=1` menambah lagi.
- Ulang tangkapan layar: `node scripts/capture-demo.mjs`.

### Peta akun → flow yang bisa dicek

| Akun (`…@demo.annabadigital.io`) | Peran | Yang bisa diperagakan |
|---|---|---|
| Super Admin (Anda / `sarah.wijaya@annabadigital.io` lokal) | Super Admin | Semua layar; **Aset Saya**: proyektor belum dikonfirmasi (tekan "Konfirmasi penerimaan"); permintaan sendiri; pelepasan menunggu; log audit, peristiwa keamanan, sesi, organisasi |
| `andi.saputra` | Manajer Aset | Setujui/tolak permintaan di **Permintaan Aset**; coba setujui permintaannya sendiri → ditolak sistem; ajukan pelepasan; kelola jadwal & stock opname |
| `siti.rahmawati` | Kustodian | Penuhi permintaan yang sudah disetujui (serahkan aset); hitung pemeriksaan acak yang sedang berjalan; biaya **tidak terlihat** |
| `bambang.hidayat` | Teknisi | Perintah kerja yang ditugaskan: mulai, centang checklist, catat biaya, selesaikan |
| `dewi.anggraini` | Kontroler Keuangan | Setujui pelepasan yang menunggu; run penyusutan; coba ubah bulan tertutup → ditolak; koreksi bertanda; fiskal |
| `hendra.kurniawan` | Admin Pengguna | Undangan, tangguhkan/aktifkan; coba beri peran yang lebih tinggi dari miliknya → ditolak |
| `ratna.wulandari` | Auditor | Log audit, peristiwa keamanan, laporan dan ekspor — hanya baca |
| `fajar.ramadhan` | Karyawan | Aset Saya dengan 2 tanda terima belum dikonfirmasi; laporan kerusakan menunggu; menu terbatas |
| `putri.maharani`, `intan.permatasari` | Karyawan | Permintaan akses menunggu (Admin bisa setujui/tolak di **Permintaan Akses**) |
| `yoga.prasetyo` | Karyawan | Permintaan penutupan akun menunggu (**Penutupan Akun**) |
| `rudi.hermawan` | Karyawan | Terkunci ±15 menit setelah seeding (lihat **Peristiwa Keamanan**); laporan kehilangan menunggu |
| `lukman.hakim` / `dimas.saputro` | Karyawan | Ditangguhkan / dinonaktifkan (tidak bisa login) |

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
| Stok ATK/APD/mess per lokasi, APD per pekerja, stok menipis | Manual | Kadang | Ya (modul persediaan) | **Ya**, terpisah dari aset; biaya per pusat biaya |
| Kendaraan GA: km/jam, servis per km, STNK/pajak/KIR/asuransi dengan pengingat | Manual | Bervariasi | Ya (modul armada) | **Ya**, sopir mencatat km sendiri; belum GPS |
| BBM per kendaraan (km/liter, struk, biaya per km) | Manual | Jarang | Ya (modul armada) | **Ya**, sopir mencatat sendiri, odometer memicu servis; belum kartu BBM |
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
- **Kendaraan**: km/jam diisi manual (oleh pemegang atau GA), belum terhubung GPS/telematika. Catatan BBM sudah ada (lihat 09-feature-notes), tanpa kartu BBM atau impor tagihan SPBU; pemesanan kendaraan pool ada di aplikasi helpdesk GA.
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

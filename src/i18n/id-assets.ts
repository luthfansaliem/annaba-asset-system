/** Indonesian text for the asset-management screens. Merged over the base dictionary in index.ts (entries here win on a clash). */
const idAssets: Record<string, string> = {
  // menu and headings
  "Assets": "Aset", "Asset Register": "Daftar Aset", "Categories": "Kategori", "Locations": "Lokasi", "Cost Centers": "Pusat Biaya",
  "Asset Categories": "Kategori Aset", "Every asset, where it is and what state it is in.": "Setiap aset, di mana lokasinya, dan bagaimana kondisinya.",
  "Kinds of assets. The tag prefix and custom fields come from the category.": "Jenis aset. Awalan tag dan kolom tambahan berasal dari kategori.",
  "Where assets are: branches, buildings, floors and rooms.": "Lokasi aset: cabang, gedung, lantai, dan ruangan.", "The departments or budgets that own assets.": "Departemen atau anggaran yang memiliki aset.",
  // register
  "Add Asset": "Tambah Aset", "Edit asset": "Ubah aset", "Register asset": "Daftarkan aset", "Asset saved.": "Aset disimpan.", "Asset {tag} registered.": "Aset {tag} didaftarkan.",
  "The asset tag is assigned automatically when you save.": "Tag aset diberikan otomatis saat Anda menyimpan.", "Search assets": "Cari aset", "Search by tag, name or serial number…": "Cari berdasarkan tag, nama, atau nomor seri…",
  "All categories": "Semua kategori", "All statuses": "Semua status", "Active assets": "Aset aktif", "Archived": "Diarsipkan", "Show": "Tampilkan",
  "No assets found": "Aset tidak ditemukan", "No assets yet": "Belum ada aset", "Register your first asset to start the register.": "Daftarkan aset pertama Anda untuk memulai daftar aset.",
  "Tag": "Tag", "Asset": "Aset", "Category": "Kategori", "Status": "Status", "Location": "Lokasi", "Cost center": "Pusat biaya", "Serial number": "Nomor seri", "Notes": "Catatan", "Currency": "Mata uang",
  "Acquisition date": "Tanggal perolehan", "Acquisition cost": "Biaya perolehan", "Warranty until": "Garansi sampai", "Last updated": "Terakhir diperbarui",
  "Choose a category…": "Pilih kategori…", "— None —": "— Tidak ada —", "— Top level —": "— Tingkat teratas —", "Details for {category}": "Detail untuk {category}",
  "Enter a name (at least 2 characters).": "Masukkan nama (minimal 2 karakter).", "Choose a category.": "Pilih kategori.", "Enter a positive amount.": "Masukkan jumlah positif.", "{label} is required.": "{label} wajib diisi.",
  "Could not load categories, locations and cost centers.": "Tidak dapat memuat kategori, lokasi, dan pusat biaya.", "Yes": "Ya", "No": "Tidak",
  "In stock": "Di gudang", "In use": "Digunakan", "In maintenance": "Dalam perawatan", "Retired": "Pensiun", "Requested": "Diminta", "Approved": "Disetujui", "Ordered": "Dipesan", "Received": "Diterima",
  "Pending disposal": "Menunggu pelepasan", "Disposed": "Dilepas", "Lost": "Hilang", "Stolen": "Dicuri", "Written off": "Dihapusbukukan",
  // custody and lifecycle
  "My Assets": "Aset Saya", "Equipment that is with you right now.": "Perlengkapan yang sedang Anda pegang.", "Nothing with you": "Tidak ada yang Anda pegang", "Assets handed to you appear here.": "Aset yang diserahkan kepada Anda akan muncul di sini.",
  "With you since": "Bersama Anda sejak", "Return by": "Kembalikan sebelum", "Condition": "Kondisi", "My assets": "Aset saya", "Held by": "Dipegang oleh",
  "Check out": "Serahkan", "Check in": "Terima kembali", "Hand out": "Serahkan", "Take back": "Terima kembali", "Change status": "Ubah status", "Custody": "Kustodian", "Custody history": "Riwayat kustodian",
  "Asset handed out.": "Aset diserahkan.", "Asset checked in.": "Aset diterima kembali.", "Status updated.": "Status diperbarui.", "Choose who receives it.": "Pilih penerimanya.", "Choose a status.": "Pilih status.",
  "Find a person": "Cari orang", "Name or email": "Nama atau email", "Person": "Orang", "Choose a person…": "Pilih orang…", "Condition on return": "Kondisi saat kembali", "Note": "Catatan",
  "A damaged asset goes to maintenance instead of back to stock.": "Aset yang rusak masuk perawatan, bukan kembali ke gudang.", "Good": "Baik", "Fair": "Cukup", "Damaged": "Rusak",
  "With {name} right now.": "Sedang bersama {name}.", "Nobody holds this asset right now.": "Tidak ada yang memegang aset ini saat ini.", "Never handed out": "Belum pernah diserahkan", "From": "Dari", "To": "Sampai", "Now": "Sekarang",
  "by {name}": "oleh {name}", "due {date}": "jatuh tempo {date}", "New status": "Status baru", "Choose a status…": "Pilih status…", "Reason": "Alasan", "No status changes are possible from here.": "Tidak ada perubahan status yang mungkin dari sini.",
  "Handed out": "Diserahkan", "Taken back": "Diterima kembali", "Status changed": "Status berubah",
  // import / export / summary
  "Export CSV": "Ekspor CSV", "Import CSV": "Impor CSV", "Import assets": "Impor aset", "Register many assets at once from a CSV file. Nothing is saved until you confirm.": "Daftarkan banyak aset sekaligus dari file CSV. Tidak ada yang disimpan sebelum Anda mengonfirmasi.",
  "The file is larger than 500 KB.": "File lebih besar dari 500 KB.", "Choose a CSV file first.": "Pilih file CSV terlebih dahulu.", "(optional). Up to 500 rows.": "(opsional). Maksimal 500 baris.",
  "Import {n} assets": "Impor {n} aset", "{created} registered, {failed} skipped.": "{created} didaftarkan, {failed} dilewati.", "{ok} of {total} rows are ready{skipped}.": "{ok} dari {total} baris siap{skipped}.", "will be skipped": "akan dilewati",
  "Warranty ends within 30 days": "Garansi berakhir dalam 30 hari", "Warranty expired": "Garansi habis", "Without a location": "Tanpa lokasi", "{n} archived": "{n} diarsipkan", "Acquisition cost ({cur})": "Biaya perolehan ({cur})",
  "assets": "aset", "Assets by status": "Aset menurut status", "Top categories": "Kategori teratas",
  // labels
  "Asset labels": "Label aset", "Print and stick one on each asset. Scanning the code opens the asset.": "Cetak dan tempel satu pada setiap aset. Memindai kode akan membuka aset tersebut.",
  "Print": "Cetak", "Print label": "Cetak label", "Print labels": "Cetak label", "No assets selected.": "Tidak ada aset yang dipilih.",
  // detail
  "Back to register": "Kembali ke daftar", "Asset sections": "Bagian aset", "Details": "Detail", "Category details": "Detail kategori", "History": "Riwayat", "No history yet": "Belum ada riwayat",
  "Everything that happened to this asset, newest first.": "Semua yang terjadi pada aset ini, terbaru lebih dulu.", "Registered": "Didaftarkan", "Updated": "Diperbarui", "Restored": "Dipulihkan",
  "Archive": "Arsipkan", "Restore": "Pulihkan", "Reason (required)": "Alasan (wajib)", "It leaves the active register but its history stays. You can restore it later.": "Aset keluar dari daftar aktif tetapi riwayatnya tetap ada. Anda dapat memulihkannya nanti.",
  "Asset archived.": "Aset diarsipkan.", "Asset restored.": "Aset dipulihkan.", "Archive {name}?": "Arsipkan {name}?",
  // master data
  "Show archived": "Tampilkan yang diarsipkan", "Save": "Simpan", "Code": "Kode", "Type": "Jenis", "Label": "Label", "Key": "Kunci", "Inside": "Berada di dalam",
  "{noun} restored.": "{noun} dipulihkan.", "{noun} archived.": "{noun} diarsipkan.", "Archive this {noun}?": "Arsipkan {noun} ini?",
  "It can't be chosen for new assets. Existing assets keep their link. You can restore it later.": "Tidak dapat dipilih untuk aset baru. Aset yang sudah ada tetap terhubung. Anda dapat memulihkannya nanti.",
  "Use 2–6 letters or digits.": "Gunakan 2–6 huruf atau angka.", "Use letters, digits, '.', '_' or '-'.": "Gunakan huruf, angka, '.', '_' atau '-'.",
  "Category saved.": "Kategori disimpan.", "Edit category": "Ubah kategori", "Add Category": "Tambah Kategori", "Tag prefix": "Awalan tag", "Fixed because assets already use this category.": "Tetap karena sudah ada aset yang memakai kategori ini.",
  "Parent category": "Kategori induk", "Default useful life (months)": "Umur manfaat default (bulan)", "Needs maintenance": "Perlu perawatan", "Custom fields": "Kolom tambahan",
  "Extra details to record for assets of this category, such as RAM or plate number.": "Detail tambahan untuk aset kategori ini, misalnya RAM atau nomor polisi.",
  "Choices (comma separated)": "Pilihan (pisahkan dengan koma)", "Remove field": "Hapus kolom", "Add field": "Tambah kolom", "Required": "Wajib", "No categories yet": "Belum ada kategori",
  "Text": "Teks", "Number": "Angka", "Date": "Tanggal", "Choice": "Pilihan", "Yes / no": "Ya / tidak",
  "Location saved.": "Lokasi disimpan.", "Edit location": "Ubah lokasi", "Add Location": "Tambah Lokasi", "Branch, building, floor, room…": "Cabang, gedung, lantai, ruangan…", "No locations yet": "Belum ada lokasi",
  "Cost center saved.": "Pusat biaya disimpan.", "Edit cost center": "Ubah pusat biaya", "Add Cost Center": "Tambah Pusat Biaya", "No cost centers yet": "Belum ada pusat biaya",
};
export default idAssets;

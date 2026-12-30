# SIMPOS FrontDesk (WinUI 3 / .NET 8)

Aplikasi Kasir FrontDesk modern berbasis **WinUI 3 (.NET 8)** yang seragam secara visual & arsitektur dengan **SIMPOS BackOffice**, serta mempertahankan 100% logika bisnis `KASIR.exe`.

## Fitur Utama
- **Login & Gate Buka Shift** (`SETORAN_KASIR` `STATUS = 1` / `0`).
- **Layar Kasir Keyboard-First**: Barcode scanner HID wedge (`*Qty` prefix), `TambahJmlBrgSama`, multi-satuan (`KONVERSI_SATUAN.S_BARCODE`), level member, grosir bertingkat, promo item/jumlah/bonus/total, alert kartu member expired (+ perpanjang 1 klik) & ulang tahun member, validasi `IJIN_STOKMIN` & `HargaLbhRendah`, serta **Supervisor Override** (`POST /api/auth/verify-supervisor`).
- **Multi-Payment**: Tunai (quick cash), Kartu Debet / Kartu Kredit (auto-load biaya admin bank), Single & Multi-Voucher (dengan `MenuFlyout` picker, validasi `MIN_BELI_VOUCHER` & reset diskon), Tukar Poin Member, Kredit/Cicilan dengan DP & batas kredit, **Preview Struk** inline, dan pembulatan (`SETING.PEMBULATAN`).
- **Hardware Bridge Native Windows**: Cetak struk thermal ESC/POS 40 kolom (80mm) & 32 kolom (58mm) via `winspool.drv` (termasuk slip promo voucher & Laporan Kasir), deteksi daftar printer Windows (`EnumPrinters`), pembuka laci kasir USB/Port (`CashDrawerCode`), pengaturan terminal (`Setting.ini`), dan **Dual-Screen Customer Display**.
- **Operasional Lengkap (`KASIR.exe` Parity)**:
  - *Transaksi*: Edit Baris Keranjang (`F2`), Pending & Recall, Retur Penjualan multi-item dari nota, Cetak Ulang Struk dengan filter tanggal & live monospace preview, Jasa / Service (3 tab + cicilan), Pemakaian Barang Internal (dengan otorisasi supervisor).
  - *Member*: Katalog Barang (`F7`), Pendaftaran / Edit & Perpanjang Member cepat, Cek Riwayat Poin, Tukar Poin (Barang & Voucher), Pemberian Hadiah, Info Promo Aktif.
  - *Kas & Shift*: Petty Cash (`F9`), Bayar Cicilan Piutang, Tutup Shift & Setoran Kasir (pecahan `Tunai` + pengeluaran `Keluar` multi-baris + selisih), Kalkulator (`calc.exe`).

## Shortcut Keyboard Kasir
- `F2` — Edit Baris Keranjang (Qty / Satuan / Harga / Diskon)
- `Delete` — Hapus Baris Keranjang Terpilih
- `F4` — Buka Dialog Pembayaran (`F12` di dalam dialog untuk Proses & Simpan)
- `F7` — Katalog Barang, Paket (`BARANG_GABUNGAN`) & Stok Gudang
- `F8` — Pilih Pelanggan / Member
- `F9` — Kas Kecil / Petty Cash
- `F10` — Cari Barang Cepat
- `F11` — Toggle Fullscreen / Maximize
- `Ctrl+P` — Simpan Transaksi Pending (+ opsi cetak Order Pending)
- `Ctrl+R` — Recall / Kelola Pending (+ preview isi item)
- `Ctrl+T` — Tukar Poin Member (Barang / Voucher)
- `Ctrl+B` — Batalkan Transaksi (dengan Otorisasi Supervisor)
- `Ctrl+L` — Buka Cash Drawer

## Menjalankan & Build
```powershell
# Jalankan unit test
dotnet test FrontDesk.Tests\FrontDesk.Tests.csproj -p:Platform=x64

# Build aplikasi WinUI 3 (x64)
dotnet build FrontDesk\FrontDesk.csproj -p:Platform=x64
```


# SIMPOS FrontDesk

![Version](https://img.shields.io/badge/version-1.0.0-blue)
![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D6)
![Framework](https://img.shields.io/badge/.NET-8.0%20%7C%20WinUI%203-512BD4)
![Printer](https://img.shields.io/badge/printer-ESC%2FPOS%2058mm%20%2F%2080mm-0F766E)

Aplikasi kasir **Point of Sale (POS)** modern berbasis **WinUI 3 (.NET 8)** yang dirancang untuk kecepatan transaksi *keyboard-first*, konsistensi visual Fluent 2 dengan **SIMPOS BackOffice**, dan paritas penuh aturan bisnis `KASIR.exe`.

---

## Ekosistem SIMPOS

| Komponen | Repository | Deskripsi |
| --- | --- | --- |
| **API Service** | [asifdzaki93/KasirApiService](https://github.com/asifdzaki93/KasirApiService) | Backend REST API bridge ke Firebird 2.5 (`DATA.FDB`), PDF, AI proxy, & Tunnel |
| **BackOffice Desktop** | [asifdzaki93/BackOffice](https://github.com/asifdzaki93/BackOffice) | Manajemen master data, pembelian, inventori, analitik, PDF, & Utility (WinUI 3) |
| **FrontDesk POS** | [asifdzaki93/FrontDesk](https://github.com/asifdzaki93/FrontDesk) | Aplikasi kasir *keyboard-first*, multi-payment, & cetak thermal ESC/POS (WinUI 3) |
| **BackOffice Android** | [asifdzaki93/BackOffice-Android](https://github.com/asifdzaki93/BackOffice-Android) | Aplikasi monitoring, master, pembelian, & scanner barcode mobile (Compose) |

---

## Fitur Utama

- **Login & Gate Buka Shift:** Terintegrasi penuh dengan `SETORAN_KASIR` (`STATUS = 1` / `0`) serta pengaturan koneksi terminal (`Setting.ini` / URL API).
- **Transaksi Kasir *Keyboard-First*:**
  - Input barcode scanner HID wedge (dukungan prefix `*Qty`, contoh `5*899...`) dan opsi `TambahJmlBrgSama`.
  - Multi-satuan (`KONVERSI_SATUAN.S_BARCODE`), level harga member, grosir bertingkat, serta promo item/jumlah/bonus/total.
  - Peringatan kartu member kedaluwarsa (perpanjang 1 klik) & ulang tahun member.
  - Validasi `IJIN_STOKMIN`, `HargaLbhRendah`, serta **Supervisor Override** (`POST /api/auth/verify-supervisor`).
- **Multi-Payment Lengkap:**
  - Tunai (*quick cash*), Kartu Debet/Kredit (auto-load biaya admin bank), Single/Multi-Voucher (picker, validasi `MIN_BELI_VOUCHER`), Tukar Poin Member, serta Kredit/Cicilan dengan DP & batas kredit.
  - Pembulatan otomatis (`SETING.PEMBULATAN`) dan pratinjau struk *inline* sebelum cetak.
- **Hardware Bridge Native Windows:**
  - Cetak struk thermal **ESC/POS** 32 kolom (58mm) & 40 kolom (80mm) melalui `winspool.drv` (termasuk slip promo voucher & laporan kasir).
  - Deteksi printer Windows otomatis (`EnumPrinters`), pembuka laci kasir (`CashDrawerCode`), dan **Dual-Screen Customer Display**.
- **Operasional Lengkap (`KASIR.exe` Parity):**
  - *Transaksi:* Edit baris keranjang, Pending & Recall, Retur Penjualan multi-item, Cetak Ulang Struk dengan filter tanggal & *live monospace preview*, Jasa/Service (3 tab + cicilan), Pemakaian Barang Internal.
  - *Member:* Katalog barang & paket (`BARANG_GABUNGAN`), pendaftaran/edit/perpanjang member cepat, riwayat poin, tukar poin (barang/voucher), pemberian hadiah, & info promo aktif.
  - *Kas & Shift:* Petty Cash, bayar cicilan piutang, tutup shift & setoran kasir (pecahan tunai, pengeluaran multi-baris, selisih), serta shortcut kalkulator (`calc.exe`).

---

## Shortcut Keyboard Kasir

| Tombol | Fungsi |
| --- | --- |
| `F2` | Edit baris keranjang (Qty / Satuan / Harga / Diskon) |
| `Delete` | Hapus baris keranjang terpilih |
| `F4` | Buka dialog pembayaran (`F12` di dalam dialog untuk Proses & Simpan) |
| `F7` | Katalog barang, paket (`BARANG_GABUNGAN`) & stok gudang |
| `F8` | Pilih pelanggan / member |
| `F9` | Kas kecil / Petty Cash |
| `F10` | Cari barang cepat |
| `F11` | Toggle fullscreen / maximize |
| `Ctrl+P` | Simpan transaksi pending (+ opsi cetak order pending) |
| `Ctrl+R` | Recall / kelola transaksi pending (+ preview item) |
| `Ctrl+T` | Tukar poin member (barang / voucher) |
| `Ctrl+B` | Batalkan transaksi (dengan otorisasi supervisor) |
| `Ctrl+L` | Buka laci kasir (*cash drawer*) |

---

## Struktur Solusi (`SimposFrontDesk.sln`)

```text
FrontDesk/
├── FrontDesk/                 # UI WinUI 3 (Views, Dialogs, ViewModels, Controls, Styles)
├── FrontDesk.Core/            # Model domain, kalkulator POS, formatter struk & kontrak layanan
├── FrontDesk.Infrastructure/  # Klien KasirApiService, pembaca Setting.ini, printer ESC/POS & recovery
├── FrontDesk.Tests/           # Pengujian unit xUnit (26 test)
├── scripts/release.ps1        # Skrip publish self-contained win-x64 + paket ZIP & SHA-256
└── ../Shared/Simpos.Printing/ # Library cetak bersama (FrontDesk & BackOffice)
```

---

## Prasyarat, Build & Pengujian

- **Windows 10/11 (x64)**
- **.NET 8 SDK** (`net8.0-windows10.0.22621.0`)
- **KasirApiService** aktif (default `http://localhost:5050`)

```powershell
# Jalankan unit test
dotnet test FrontDesk.Tests\FrontDesk.Tests.csproj --nologo

# Build Debug / Release (x64)
dotnet build FrontDesk\FrontDesk.csproj -c Release -p:Platform=x64
```

## Rilis

Gunakan skrip rilis untuk mem-publish aplikasi self-contained `win-x64`, mengemas ZIP, dan menghasilkan checksum SHA-256:

```powershell
# Build paket lokal di folder _releases\
.\scripts\release.ps1 -Version "1.0.0"

# Sekaligus unggah ke GitHub Release
.\scripts\release.ps1 -Version "1.0.0" -Upload
```

Unduh rilis terbaru di halaman [Releases](https://github.com/asifdzaki93/FrontDesk/releases): ekstrak ZIP lalu jalankan `FrontDesk.exe`.

---

## Catatan

- Profil printer thermal dibagikan bersama BackOffice melalui `%LocalAppData%\Simpos\printers.json`.
- Pastikan tidak menyertakan file kredensial atau data produksi saat berkontribusi ke repository ini.

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace FrontDesk.Core.Models;

public enum PosDisplayScale
{
    Standar = 0,
    Berdiri = 1,
    EkstraBesar = 2
}

public sealed class TerminalSettings
{
    public string ApiBaseUrl { get; set; } = "http://localhost:5050";
    public bool TambahJmlBrgSama { get; set; } = true;
    public bool CashierPrinterUSB { get; set; } = true;
    public string PrinterName { get; set; } = string.Empty;
    public int ReceiptColumns { get; set; } = 40; // 40 (80mm) or 32 (58mm)
    public bool PrinterConfirm { get; set; } = true;
    public bool AlertRetur { get; set; }
    public bool HargaLbhRendah { get; set; } = true;
    public bool DualScreenEnabled { get; set; }
    public bool TouchMode { get; set; }
    public PosDisplayScale DisplayScale { get; set; } = PosDisplayScale.Berdiri;
    public string PortCashDrawer { get; set; } = "USB1";
    public byte[] CashDrawerCode { get; set; } = [27, 112, 0, 64, 240];
    public string LastUser { get; set; } = "admin";

    public static byte[] ParseByteCsv(string? csv)
    {
        var list = new List<byte>();
        foreach (var part in (csv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (byte.TryParse(part.Trim(), out byte b))
                list.Add(b);
        }
        return [.. list];
    }
}

public sealed class StoreRuntimeSettings
{
    public string NamaPerusahaan { get; set; } = "SIMPOS";
    public string Alamat { get; set; } = string.Empty;
    public string Telp { get; set; } = string.Empty;
    public string GudangPenjualan { get; set; } = "GD01";
    public bool AktifSetoranKasir { get; set; } = true;
    public bool AktifPromo { get; set; } = true;
    public bool AktifLevel { get; set; } = true;
    public bool IjinStokMin { get; set; } = true;
    public bool IjinUserUpdateJual { get; set; }
    public bool IjinUserUpdateDiskon { get; set; }
    public decimal NilaiPoin { get; set; }
    public decimal MinBeliVoucher { get; set; }
    public decimal Pembulatan { get; set; }
    public int FieldNamaStruk { get; set; }
}

public sealed class UserSession
{
    public string Token { get; set; } = string.Empty;
    public string UsrId { get; set; } = string.Empty;
    public string KodeKaryawan { get; set; } = string.Empty;
    public string NamaKaryawan { get; set; } = string.Empty;
    public string UsrLevel { get; set; } = "Kasir";
    public HashSet<string> AllowedMenus { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsAdminOrSupervisor =>
        UsrLevel.Equals("Administrator", StringComparison.OrdinalIgnoreCase) ||
        UsrLevel.Equals("Supervisor", StringComparison.OrdinalIgnoreCase);

    public bool HasMenu(string idMenu) => IsAdminOrSupervisor || AllowedMenus.Contains(idMenu);
}

public sealed class ActiveShiftInfo
{
    public string Notrans { get; set; } = string.Empty;
    public string KodeKaryawan { get; set; } = string.Empty;
    public decimal SaldoAwal { get; set; }
    public string TglMasuk { get; set; } = string.Empty;
    public string JamMasuk { get; set; } = string.Empty;
}

public sealed class CustomerStatusModel
{
    public string KodePelanggan { get; set; } = "Tunai";
    public string NamaPelanggan { get; set; } = "Tunai";
    public string Alamat { get; set; } = string.Empty;
    public string Kota { get; set; } = string.Empty;
    public string NoTlp { get; set; } = string.Empty;
    public string NoHp { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? TglLahir { get; set; }
    public string PLevel { get; set; } = string.Empty;
    public int Poin { get; set; }
    public int StPoin { get; set; }
    public string? Expired { get; set; }
    public bool IsExpired { get; set; }
    public bool IsBirthdayToday { get; set; }
    public int? Age { get; set; }
    public decimal BatasKredit { get; set; }
    public decimal PiutangBerjalan { get; set; }
    public decimal SisaBatasKredit { get; set; }

    public bool IsMember => !string.Equals(KodePelanggan, "Tunai", StringComparison.OrdinalIgnoreCase);
}

public sealed record UnitOption(string KodeSatuan, decimal JmlKonversi, decimal HrgPersatuan)
{
    public string DisplayLabel => JmlKonversi > 1m ? $"{KodeSatuan} (isi {JmlKonversi:0.##})" : KodeSatuan;
}

public partial class CartItemModel : ObservableObject
{
    [ObservableProperty] private int _no;
    [ObservableProperty] private string _kodeBarang = string.Empty;
    [ObservableProperty] private string _namaBarang = string.Empty;
    [ObservableProperty] private string _satuanDasar = "PCS";
    [ObservableProperty] private string _satuanJual = "PCS";
    [ObservableProperty] private decimal _jmlKonversi = 1m;
    [ObservableProperty] private decimal _qty = 1m;
    [ObservableProperty] private decimal _hargaBeli;
    [ObservableProperty] private decimal _hargaSatuan;
    [ObservableProperty] private decimal _diskonPersen;
    [ObservableProperty] private decimal _diskonNominal;
    [ObservableProperty] private decimal _subtotal;
    [ObservableProperty] private decimal _stokAkhir;
    [ObservableProperty] private string _sumberHarga = "Normal";
    [ObservableProperty] private string? _kodeBarangBonus;
    [ObservableProperty] private string? _namaBarangBonus;
    [ObservableProperty] private decimal? _hargaOverride;
    [ObservableProperty] private bool _hasManualDiscount;
    [ObservableProperty] private bool _isActiveRow;

    private static readonly System.Globalization.CultureInfo IdCulture = System.Globalization.CultureInfo.GetCultureInfo("id-ID");

    public ObservableCollection<UnitOption> AvailableUnits { get; } = [];

    public bool IsEvenRow => No % 2 == 0;
    public bool HasBonus => !string.IsNullOrWhiteSpace(KodeBarangBonus);
    public bool HasSpecialPricing => !string.Equals(SumberHarga, "Normal", StringComparison.OrdinalIgnoreCase);
    public bool HasLineDiscount => DiskonNominal > 0m;
    public string SubtotalFormatted => $"Rp {Subtotal.ToString("N0", IdCulture)}";
    public string HargaSatuanFormatted => $"Rp {HargaSatuan.ToString("N0", IdCulture)}";
    public string DiscountBadgeText => DiskonPersen > 0m
        ? $"Hemat {DiskonPersen:0.##}% (-Rp {DiskonNominal.ToString("N0", IdCulture)})"
        : $"Hemat Rp {DiskonNominal.ToString("N0", IdCulture)}";

    public string UnitPriceMetaText => JmlKonversi > 1m
        ? $"@ {HargaSatuanFormatted} / {SatuanJual} (×{JmlKonversi:0.##} {SatuanDasar})  •  {KodeBarang}  •  {SumberHarga}"
        : $"@ {HargaSatuanFormatted} / {SatuanJual}  •  {KodeBarang}  •  {SumberHarga}";

    public string SubInfoText => JmlKonversi > 1m
        ? $"{KodeBarang} • {SatuanJual} (×{JmlKonversi:0.##} {SatuanDasar}) • {SumberHarga}"
        : $"{KodeBarang} • {SatuanJual} • {SumberHarga}";

    partial void OnNoChanged(int value) => OnPropertyChanged(nameof(IsEvenRow));

    public void RecalcSubtotal()
    {
        decimal gross = HargaSatuan * Qty;
        if (DiskonPersen > 0m && DiskonNominal <= 0m)
            DiskonNominal = Math.Round(gross * (DiskonPersen / 100m), 2, MidpointRounding.AwayFromZero);
        Subtotal = Math.Max(0m, gross - DiskonNominal);
        OnPropertyChanged(nameof(SubtotalFormatted));
        OnPropertyChanged(nameof(HargaSatuanFormatted));
        OnPropertyChanged(nameof(UnitPriceMetaText));
        OnPropertyChanged(nameof(HasLineDiscount));
        OnPropertyChanged(nameof(DiscountBadgeText));
        OnPropertyChanged(nameof(SubInfoText));
        OnPropertyChanged(nameof(HasBonus));
        OnPropertyChanged(nameof(HasSpecialPricing));
    }
}

public sealed record ItemQuoteDto(
    string KodeBarang,
    string NamaBarang,
    string SatuanDasar,
    string Satuan,
    decimal JmlKonversi,
    decimal Qty,
    decimal HargaBeli,
    decimal HargaSatuan,
    decimal DiskonPersen,
    decimal DiskonNominal,
    decimal Subtotal,
    decimal StokAkhir,
    string SumberHarga,
    string? KodeBarangBonus,
    string? NamaBarangBonus,
    decimal QtyTerjual = 0m);

public sealed record CartPromoDto(
    string KodePromo,
    string Operator,
    decimal NominalMinimal,
    decimal PotonganPersen,
    string? KodeBarangBonus,
    string? NamaBarangBonus);

public sealed record BankOption(string KodeBank, string NamaBank, decimal BiayaAdmin)
{
    public string DisplayLabel => BiayaAdmin > 0m ? $"{NamaBank} ({BiayaAdmin:0.##}%)" : NamaBank;
}

public sealed record VoucherCheckDto(string KodeVoucher, decimal Nilai, bool Valid, string? Error);

public sealed record SaleCreatedDto(
    string Notrans,
    decimal TotalTrans,
    decimal TotalKredit,
    decimal Dibayar,
    decimal Kembalian,
    int PoinDidapat,
    int TotalPoinPelanggan,
    bool GetVoucher,
    string? GetVoucherKode);

public sealed record PendingSummaryDto(
    string Notrans,
    string KodePelanggan,
    string NamaPelanggan,
    string CaraBayar,
    int ItemCount,
    decimal Total);

public sealed record PendingLineDto(
    string KodeBarang,
    string NamaBarang,
    decimal QtyJual,
    string SatuanJual,
    decimal HrgJual,
    decimal Diskon);

public sealed record SetoranSummaryDto(
    string Notrans,
    string KodeKaryawan,
    decimal SaldoAwal,
    decimal TotalTrans,
    decimal TotalRetur,
    decimal TotalPotongan,
    decimal TotalBiaya,
    decimal TotalKredit,
    decimal TotalVoucher,
    decimal TotalKartuKredit,
    decimal TotalDebet,
    decimal TotalPoin,
    decimal ExpectedTunai,
    decimal ExpectedDrawer);

public partial class DenominationRow : ObservableObject
{
    [ObservableProperty] private string _jenis = "Tunai";
    [ObservableProperty] private decimal _nominal;
    [ObservableProperty] private int _jml;
    [ObservableProperty] private string _keterangan = string.Empty;

    public decimal Subtotal => Nominal * Jml;

    partial void OnJmlChanged(int value) => OnPropertyChanged(nameof(Subtotal));
    partial void OnNominalChanged(decimal value) => OnPropertyChanged(nameof(Subtotal));
}

public sealed class ReceiptData
{
    public string StoreName { get; set; } = "SIMPOS";
    public string StoreAddress { get; set; } = string.Empty;
    public string StorePhone { get; set; } = string.Empty;
    public string Header1 { get; set; } = string.Empty;
    public string Header2 { get; set; } = string.Empty;
    public string Footer1 { get; set; } = "Terima Kasih Atas Kunjungan Anda";
    public string Footer2 { get; set; } = string.Empty;
    public string Footer3 { get; set; } = string.Empty;
    public string Notrans { get; set; } = string.Empty;
    public string Tanggal { get; set; } = string.Empty;
    public string Kasir { get; set; } = string.Empty;
    public string Member { get; set; } = "Tunai";
    public string CaraBayar { get; set; } = "Tunai";
    public List<ReceiptLineItem> Items { get; set; } = [];
    public decimal Subtotal { get; set; }
    public decimal Diskon { get; set; }
    public decimal Potongan { get; set; }
    public decimal BiayaLain { get; set; }
    public decimal GrandTotal { get; set; }
    public decimal Dibayar { get; set; }
    public decimal NilaiVoucher { get; set; }
    public decimal NilaiPoin { get; set; }
    public string? JenisKartu { get; set; }
    public decimal NilaiKartu { get; set; }
    public decimal AdminKartuNilai { get; set; }
    public string? NoRefBank { get; set; }
    public decimal TotalKredit { get; set; }
    public string? TglJatuhTempo { get; set; }
    public decimal Kembalian { get; set; }
    public decimal TotalHemat { get; set; }
    public int PoinDidapat { get; set; }
    public int TotalPoinMember { get; set; }
    public string? PromoVoucherKode { get; set; }
    public decimal PromoVoucherNilai { get; set; }
    public string? PromoVoucherAkhir { get; set; }
    public string? PromoVoucherKet1 { get; set; }
}

public sealed record ReceiptLineItem(string Nama, decimal Qty, string Satuan, decimal Harga, decimal Diskon, decimal Subtotal);

public sealed record ReturnableLineDto(
    string KodeBarang,
    string NamaBarang,
    string Satuan,
    decimal QtyBeli,
    decimal JmlRetur,
    decimal MaxRetur,
    decimal HargaJual);

public sealed record RewardItemDto(
    string KodeBarang,
    string NamaBarang,
    string Satuan,
    decimal HrgJual,
    int PoinPenukaran,
    decimal StokAkhir);

public sealed record ReturnableInvoiceHeaderDto(string Notrans, string Tanggal, string NamaPelanggan, string CaraBayar, int StatusTerbayar);

public sealed record ReturnableInvoiceDto(ReturnableInvoiceHeaderDto Header, List<ReturnableLineDto> Items);

public sealed record LoyaltyHistoryRow(string Tanggal, string Notrans, string Jenis, string Keterangan, decimal Nilai);

public sealed record PettyCashRow(string Tanggal, string Notrans, string Jenis, string Keterangan, decimal Masuk, decimal Keluar, decimal Saldo);

public sealed record ReceivableRow(
    string Notrans,
    string Tanggal,
    string KodePelanggan,
    string NamaPelanggan,
    decimal TotalTrans,
    decimal SisaPiutang,
    int SetoranKe,
    string TglJatuhTempo,
    bool IsOverdue = false,
    int CicilanTerbayar = 0,
    int JmlCicilan = 0);

public sealed record BundleComponentDto(string KodeBarang, string NamaBarang, decimal Qty);
public sealed record BundleDto(string KodeBarang, string NamaBarang, decimal HargaJual, List<BundleComponentDto> Components);

public sealed record ServiceOrderRow(
    string Notrans,
    string KodeService,
    string Pelanggan,
    string Keterangan,
    string Status,
    decimal JmlBayar,
    int StatusTerbayar,
    string TglTerima,
    string TglSelesai);

public sealed record ServiceCatalogRow(string KodeService, string NamaService, decimal Biaya)
{
    public string DisplayLabel => $"{NamaService} (Rp {Biaya:N0})";
}

public sealed record ServiceInstallmentRow(int CicilanKe, string TglSetor, decimal JmlBayar, int Terbayar, decimal Potongan, decimal Denda);

public sealed record VoucherListRow(string KodeVoucher, decimal Nilai, string TglMulai, string TglAkhir, int Jml, int Penukaran, int Status);

public sealed record PromoSummaryRow(string Kategori, string Kode, string Detail, string Periode);

public sealed record GudangStockRow(string KodeGudang, decimal StokAkhir);


using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;

namespace FrontDesk.Core.ViewModels.Dialogs;

// ─── 19. ACTIVE PROMOS DIALOG VIEWMODEL ──────────────────────────────────────
public sealed class PromoSummaryRowVm
{
    public string Kategori { get; }
    public string TitleText { get; }
    public string PeriodeText { get; }

    public PromoSummaryRowVm(PromoSummaryRow row)
    {
        Kategori = row.Kategori;
        TitleText = $"{row.Kode} — {row.Detail}";
        PeriodeText = $"Periode: {row.Periode}";
    }
}

public sealed class ActiveVoucherRowVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public VoucherListRow Row { get; }
    public string KodeVoucher => Row.KodeVoucher;
    public string PeriodeText => $"Berlaku: {Row.TglMulai} s/d {Row.TglAkhir}";
    public string QuotaBadge => $"Pakai {Row.Penukaran}/{Row.Jml}";
    public string NilaiText => $"Rp {Row.Nilai.ToString("N0", Id)}";

    public ActiveVoucherRowVm(VoucherListRow row) => Row = row;
}

public sealed partial class ActivePromosDialogViewModel : DialogViewModelBase
{
    private readonly IKasirApiClient _api;

    public bool PickVoucherMode { get; }
    public string DialogTitle { get; }
    public string PrimaryButtonLabel { get; }

    public ObservableCollection<PromoSummaryRowVm> Promos { get; } = [];
    public ObservableCollection<ActiveVoucherRowVm> Vouchers { get; } = [];

    [ObservableProperty] private ActiveVoucherRowVm? _selectedVoucher;
    [ObservableProperty] private bool _isPromosEmpty;
    [ObservableProperty] private bool _isVouchersEmpty;

    public string? SelectedVoucherCode { get; private set; }

    public ActivePromosDialogViewModel(IKasirApiClient api, bool pickVoucherMode = false)
    {
        _api = api;
        PickVoucherMode = pickVoucherMode;
        DialogTitle = pickVoucherMode ? "Pilih Voucher Diskon Aktif" : "Daftar Promo & Voucher Aktif";
        PrimaryButtonLabel = pickVoucherMode ? "Gunakan Voucher" : string.Empty;
    }

    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            var pr = await _api.GetPromosSummaryAsync(DialogToken);
            Promos.Clear();
            if (pr.Success && pr.Data is not null)
            {
                foreach (var p in pr.Data)
                    Promos.Add(new PromoSummaryRowVm(p));
            }
            IsPromosEmpty = Promos.Count == 0;

            var vr = await _api.GetVouchersAsync(DialogToken);
            Vouchers.Clear();
            if (vr.Success && vr.Data is not null)
            {
                foreach (var v in vr.Data.Where(v => v.Status == 1))
                    Vouchers.Add(new ActiveVoucherRowVm(v));
            }
            IsVouchersEmpty = Vouchers.Count == 0;
            SelectedVoucher = Vouchers.FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void CommitSelection()
    {
        if (SelectedVoucher is not null)
            SelectedVoucherCode = SelectedVoucher.KodeVoucher;
    }
}

// ─── 20. TERMINAL SETTINGS DIALOG VIEWMODEL ──────────────────────────────────
public sealed partial class TerminalSettingsDialogViewModel : DialogViewModelBase
{
    private readonly IKasirApiClient _api;
    private readonly IHardwareBridgeService _hardware;
    private readonly TerminalSettings _settings;

    public IReadOnlyList<string> InstalledPrinters { get; }
    public IReadOnlyList<string> PaperSizeOptions { get; } = ["80mm (40 Kolom)", "58mm (32 Kolom)"];
    public IReadOnlyList<string> SerialBaudRateOptions { get; } = ["9600", "19200", "38400", "57600", "115200"];
    public IReadOnlyList<string> DrawerPresetOptions { get; } =
    [
        "Epson / Umum (27,112,0,64,240)",
        "Star Micronics (27,7,11,55,7)",
        "Citizen / Bixolon (27,112,0,25,250)",
        "Samsung / SRP (27,112,1,50,250)",
        "Custom (Isi Manual)"
    ];
    public ObservableCollection<string> MonitorOptions { get; } = ["Monitor 1 (Utama)", "Monitor 2 (Pelanggan)", "Monitor 3"];
    public IReadOnlyList<string> DisplayScaleOptions { get; } =
    [
        "Standar (Duduk / Dekat ~50cm)",
        "Berdiri / Meja Kasir (Default ~90cm)",
        "Ekstra Besar (Jarak Jauh >110cm)"
    ];

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Server API URL wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(ApiUrlError))]
    private string _apiBaseUrl;

    [ObservableProperty] private string _printerName;
    [ObservableProperty] private int _selectedPaperSizeIndex;
    [ObservableProperty] private bool _cashierPrinterUsb;
    [ObservableProperty] private bool _printerConfirm;
    [ObservableProperty] private bool _receiptEnabled;
    [ObservableProperty] private bool _useServerPrintBehavior;
    [ObservableProperty] private bool _localAutoPrint;
    [ObservableProperty] private bool _localPrintLogoOnReceipt;
    [ObservableProperty] private int _selectedReceiptBaudIndex = 4; // 115200

    [ObservableProperty] private bool _drawerEnabled;
    [ObservableProperty] private bool _drawerAutoOpenOnCash;
    [ObservableProperty] private int _selectedDrawerPresetIndex;
    [ObservableProperty] private int _selectedDrawerBaudIndex; // 9600
    [ObservableProperty] private string _portCashDrawer;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Kode pulsa drawer wajib diisi (misal: 27,112,0,64,240).")]
    [NotifyPropertyChangedFor(nameof(DrawerCodeError))]
    private string _drawerCodeCsv;

    [ObservableProperty] private bool _vfdEnabled;
    [ObservableProperty] private string _vfdPortName = "COM2";
    [ObservableProperty] private int _selectedVfdBaudIndex; // 9600

    [ObservableProperty] private double _labelCopiesDouble = 1.0;
    [ObservableProperty] private bool _labelShowStoreName = true;
    [ObservableProperty] private bool _labelShowName = true;
    [ObservableProperty] private bool _labelShowPrice = true;
    [ObservableProperty] private bool _labelShowUnit = true;
    [ObservableProperty] private bool _labelShowPlu = true;
    [ObservableProperty] private bool _labelShowRackCode = true;

    [ObservableProperty] private bool _tambahJmlBrgSama;
    [ObservableProperty] private bool _hargaLbhRendah;
    [ObservableProperty] private bool _dualScreenEnabled;
    [ObservableProperty] private bool _dualDisplayFollowServer = true;
    [ObservableProperty] private int _selectedDualDisplayMonitorIndex = 1;
    [ObservableProperty] private bool _imagePreview = true;
    [ObservableProperty] private double _imageTimerSecondsDouble = 5.0;
    [ObservableProperty] private bool _scanBeepEnabled = true;
    [ObservableProperty] private bool _alertRetur;
    [ObservableProperty] private bool _touchMode;
    [ObservableProperty] private int _selectedDisplayScaleIndex;

    public bool IsLocalPrintOverride => !UseServerPrintBehavior;

    partial void OnUseServerPrintBehaviorChanged(bool value) =>
        OnPropertyChanged(nameof(IsLocalPrintOverride));

    partial void OnSelectedDrawerPresetIndexChanged(int value)
    {
        var code = value switch
        {
            0 => "27,112,0,64,240",
            1 => "27,7,11,55,7",
            2 => "27,112,0,25,250",
            3 => "27,112,1,50,250",
            _ => null
        };
        if (code is not null && !string.Equals(DrawerCodeCsv?.Trim(), code, StringComparison.Ordinal))
            DrawerCodeCsv = code;
    }

    public string ApiUrlError => GetFieldError(nameof(ApiBaseUrl));
    public string DrawerCodeError => GetFieldError(nameof(DrawerCodeCsv));

    // Kebijakan terpusat dari BackOffice (read-only status di terminal)
    public string PolicyBlockBelowCostText { get; }
    public string PolicyMergeQtyText { get; }
    public string PolicyProtectDeleteText { get; }
    public string PolicyPrintConfirmText { get; }
    public string PolicyTaxRoundingText { get; }
    public string PolicyFeaturesSyncText { get; }
    public string PolicySearchCustomerSyncText { get; }

    public TerminalSettingsDialogViewModel(
        IKasirApiClient api,
        IHardwareBridgeService hardware,
        TerminalSettings settings,
        StoreRuntimeSettings? storeSettings = null)
    {
        _api = api;
        _hardware = hardware;
        _settings = settings;
        InstalledPrinters = hardware.GetInstalledPrinters();

        var ss = storeSettings ?? new StoreRuntimeSettings();
        PolicyBlockBelowCostText = $"Blokir Jual < Modal: {(ss.BlockBelowCost ? "Aktif" : "Nonaktif")}";
        PolicyMergeQtyText = $"Gabung Qty Sama: {(ss.UpdateJmlBarangSama ? "Aktif" : "Pisah Baris")}";
        PolicyProtectDeleteText = $"Proteksi Hapus Kasir: {(ss.ProteksiDeleteKasir ? "Wajib PIN" : "Tanpa PIN")}";
        PolicyPrintConfirmText = $"Struk Server: {(ss.AutoCetakStruk ? "Auto-Cetak" : (ss.KonfirmasiCetak ? "Konfirmasi" : "Manual"))}  •  Logo: {(ss.CetakLogoStruk ? "Ya" : "Tidak")}";
        PolicyTaxRoundingText = $"PPN Default: {ss.PpnPersen:0.##}%  •  Pembulatan: {(ss.Pembulatan > 1m ? $"Rp {ss.Pembulatan:N0} ({ss.ModePembulatan})" : "Nonaktif")}";
        PolicyFeaturesSyncText = $"Multi-Satuan: {(ss.AktifMultiSatuan ? "Aktif" : "Nonaktif")}  •  Grosir: {(ss.TampilHrgGrosir ? "Tampil" : "Sembunyi")}  •  BHP: {(ss.TampilBhpTransaksi ? "Prompt" : "Tidak")}";
        PolicySearchCustomerSyncText = $"Cari: {ss.IdPencarian} (Maks {ss.MaxCari})  •  Default Pelanggan: {ss.PelangganDefault}  •  Member: {(int)ss.MasaAktifMemberBulan} bln";

        _apiBaseUrl = settings.ApiBaseUrl;
        _printerName = settings.PrinterName;
        _selectedPaperSizeIndex = settings.ReceiptColumns <= 32 ? 1 : 0;
        _cashierPrinterUsb = settings.CashierPrinterUSB;
        _printerConfirm = settings.PrinterConfirm;
        _receiptEnabled = settings.ReceiptEnabled;
        _useServerPrintBehavior = settings.UseServerPrintBehavior;
        _localAutoPrint = settings.LocalAutoPrint;
        _localPrintLogoOnReceipt = settings.LocalPrintLogoOnReceipt;
        _drawerEnabled = settings.DrawerEnabled;
        _drawerAutoOpenOnCash = settings.DrawerAutoOpenOnCash;
        _portCashDrawer = settings.PortCashDrawer;
        _drawerCodeCsv = string.Join(",", settings.CashDrawerCode);
        _selectedDrawerPresetIndex = _drawerCodeCsv switch
        {
            "27,112,0,64,240" => 0,
            "27,7,11,55,7" => 1,
            "27,112,0,25,250" => 2,
            "27,112,1,50,250" => 3,
            _ => 4
        };
        _tambahJmlBrgSama = settings.TambahJmlBrgSama;
        _hargaLbhRendah = settings.HargaLbhRendah;
        _dualScreenEnabled = settings.DualScreenEnabled;
        _dualDisplayFollowServer = settings.DualDisplayFollowServer;
        _selectedDualDisplayMonitorIndex = Math.Max(0, settings.DualDisplayMonitorIndex);
        _imagePreview = settings.ImagePreview;
        _imageTimerSecondsDouble = Math.Clamp(settings.ImageTimerSeconds, 1, 60);
        _scanBeepEnabled = settings.ScanBeepEnabled;
        _alertRetur = settings.AlertRetur;
        _touchMode = settings.TouchMode;
        _selectedDisplayScaleIndex = Math.Clamp((int)settings.DisplayScale, 0, 2);

        ErrorsChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ApiBaseUrl)) OnPropertyChanged(nameof(ApiUrlError));
            else if (e.PropertyName == nameof(DrawerCodeCsv)) OnPropertyChanged(nameof(DrawerCodeError));
        };
    }

    [RelayCommand]
    public void TestPrint()
    {
        ClearMessages();
        int cols = SelectedPaperSizeIndex == 1 ? 32 : 40;
        var txt = ReceiptFormatter.FormatSalesReceiptText(new ReceiptData
        {
            StoreName = "TEST PRINTER SIMPOS",
            Notrans = "TEST-001",
            Tanggal = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
            Kasir = "Admin",
            Items = [new ReceiptLineItem("Tes Kertas Thermal", 1, "PCS", 10000m, 0m, 10000m)],
            Subtotal = 10000m,
            GrandTotal = 10000m,
            Dibayar = 10000m,
            Kembalian = 0m
        }, cols);
        var bytes = ReceiptFormatter.BuildEscPosBytes(txt, cutPaper: true);
        if (_hardware.PrintRawEscPos(PrinterName ?? string.Empty, bytes, out var err))
            InfoMessage = "Test print berhasil dikirim ke printer!";
        else
            ErrorMessage = err ?? "Test print gagal.";
    }

    [RelayCommand]
    public void TestDrawer()
    {
        ClearMessages();
        var temp = new TerminalSettings
        {
            CashierPrinterUSB = CashierPrinterUsb,
            PrinterName = PrinterName ?? string.Empty,
            PortCashDrawer = PortCashDrawer ?? "USB1",
            CashDrawerCode = TerminalSettings.ParseByteCsv(DrawerCodeCsv)
        };
        if (_hardware.OpenCashDrawer(temp, out var err))
            InfoMessage = "Perintah buka laci terkirim!";
        else
            ErrorMessage = err ?? "Gagal membuka laci.";
    }

    public Task<bool> SaveAsync() => ExecuteGuardedAsync(async ct =>
    {
        if (!ValidateForm())
            return false;

        if (!Uri.TryCreate(ApiBaseUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            ErrorMessage = "Format Server API URL tidak valid (gunakan http:// atau https://).";
            return false;
        }

        var parsedCode = TerminalSettings.ParseByteCsv(DrawerCodeCsv);
        if (parsedCode.Length == 0)
        {
            ErrorMessage = "Kode pulsa drawer tidak valid (gunakan angka byte 0..255 dipisah koma).";
            return false;
        }

        _settings.ApiBaseUrl = ApiBaseUrl.Trim().TrimEnd('/');
        _settings.PrinterName = PrinterName?.Trim() ?? string.Empty;
        _settings.ReceiptColumns = SelectedPaperSizeIndex == 1 ? 32 : 40;
        _settings.ReceiptEnabled = ReceiptEnabled;
        _settings.UseServerPrintBehavior = UseServerPrintBehavior;
        _settings.LocalAutoPrint = LocalAutoPrint;
        _settings.LocalPrintLogoOnReceipt = LocalPrintLogoOnReceipt;
        _settings.CashierPrinterUSB = CashierPrinterUsb;
        _settings.PrinterConfirm = PrinterConfirm;
        _settings.DrawerEnabled = DrawerEnabled;
        _settings.DrawerAutoOpenOnCash = DrawerAutoOpenOnCash;
        _settings.PortCashDrawer = string.IsNullOrWhiteSpace(PortCashDrawer) ? "USB1" : PortCashDrawer.Trim();
        _settings.CashDrawerCode = parsedCode;
        _settings.TambahJmlBrgSama = TambahJmlBrgSama;
        _settings.HargaLbhRendah = HargaLbhRendah;
        _settings.DualScreenEnabled = DualScreenEnabled;
        _settings.DualDisplayFollowServer = DualDisplayFollowServer;
        _settings.DualDisplayMonitorIndex = Math.Max(0, SelectedDualDisplayMonitorIndex);
        _settings.ImagePreview = ImagePreview;
        _settings.ImageTimerSeconds = double.IsNaN(ImageTimerSecondsDouble) ? 5 : Math.Clamp((int)Math.Round(ImageTimerSecondsDouble), 1, 60);
        _settings.ScanBeepEnabled = ScanBeepEnabled;
        _settings.AlertRetur = AlertRetur;
        _settings.TouchMode = TouchMode;
        _settings.DisplayScale = (PosDisplayScale)Math.Clamp(SelectedDisplayScaleIndex, 0, 2);

        var saveRes = await _api.SaveTerminalSettingsAsync(_settings, ct);
        if (!saveRes.Success)
        {
            ErrorMessage = saveRes.Error ?? "Gagal menyimpan pengaturan terminal.";
            return false;
        }
        return true;
    });
}

// ─── 21. PRICE TAG DIALOG VIEWMODEL ──────────────────────────────────────────
public sealed class PriceTagItemRowVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public ItemQuoteDto Dto { get; }
    public string NamaBarang => Dto.NamaBarang;
    public string MetaText => $"{Dto.KodeBarang} • {Dto.Satuan}";
    public string HargaText => $"Rp {Dto.HargaSatuan.ToString("N0", Id)}";

    public PriceTagItemRowVm(ItemQuoteDto dto) => Dto = dto;
}

public sealed partial class PriceTagDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly IHardwareBridgeService _hardware;
    private readonly TerminalSettings _terminal;
    private readonly StoreRuntimeSettings _storeSettings;

    public ObservableCollection<PriceTagItemRowVm> Results { get; } = [];

    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private PriceTagItemRowVm? _selectedItem;
    [ObservableProperty] private bool _isEmpty;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Range(1.0, 100.0, ErrorMessage = "Jumlah label harus antara 1 s/d 100.")]
    [NotifyPropertyChangedFor(nameof(CopiesError))]
    private double _copiesDouble = 1.0;

    [ObservableProperty] private string _tagNameText = "Pilih Barang";
    [ObservableProperty] private string _tagCodeText = "-";
    [ObservableProperty] private string _tagPriceText = "Rp 0";

    public string CopiesError => GetFieldError(nameof(CopiesDouble));

    public PriceTagDialogViewModel(
        IKasirApiClient api,
        IHardwareBridgeService hardware,
        TerminalSettings terminal,
        StoreRuntimeSettings? storeSettings = null,
        int defaultCopies = 1)
    {
        _api = api;
        _hardware = hardware;
        _terminal = terminal;
        _storeSettings = storeSettings ?? new StoreRuntimeSettings();
        _copiesDouble = Math.Clamp(defaultCopies, 1, 100);
        ErrorsChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CopiesDouble))
                OnPropertyChanged(nameof(CopiesError));
        };
    }

    partial void OnSelectedItemChanged(PriceTagItemRowVm? value)
    {
        if (value is null)
        {
            TagNameText = "Pilih Barang";
            TagCodeText = "-";
            TagPriceText = "Rp 0";
            return;
        }
        TagNameText = value.Dto.NamaBarang;
        TagCodeText = $"{value.Dto.KodeBarang}  •  /{value.Dto.Satuan}";
        TagPriceText = $"Rp {value.Dto.HargaSatuan.ToString("N0", Id)}";
    }

    [RelayCommand]
    public async Task SearchAsync()
    {
        IsBusy = true;
        try
        {
            int maxCari = Math.Clamp(_storeSettings.MaxCari <= 0 ? 100 : _storeSettings.MaxCari, 10, 500);
            string? searchBy = _storeSettings.IdPencarian is "NAMA" or "KODE" or "BARCODE" ? _storeSettings.IdPencarian : null;
            var r = await _api.SearchItemsAsync(Query?.Trim() ?? string.Empty, maxCari, searchBy, DialogToken);
            Results.Clear();
            if (r.Success && r.Data is not null)
            {
                foreach (var x in r.Data)
                    Results.Add(new PriceTagItemRowVm(x));
            }
            IsEmpty = Results.Count == 0;
            SelectedItem = Results.FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public bool PrintSelectedLabels()
    {
        if (!ValidateForm())
            return false;

        if (SelectedItem is null)
        {
            ErrorMessage = "Pilih barang yang akan dicetak label harganya.";
            return false;
        }

        var it = SelectedItem.Dto;
        int copies = double.IsNaN(CopiesDouble) || double.IsInfinity(CopiesDouble)
            ? 1
            : Math.Clamp((int)Math.Round(CopiesDouble), 1, 100);

        int w = _terminal.ReceiptColumns <= 34 ? 32 : 40;
        string sep = new('=', w);
        var sb = new StringBuilder();
        for (int i = 0; i < copies; i++)
        {
            sb.AppendLine(sep);
            sb.AppendLine(it.NamaBarang.Length > w ? it.NamaBarang[..w] : it.NamaBarang);
            sb.AppendLine($"Kode: {it.KodeBarang} / {it.Satuan}");
            sb.AppendLine($"HARGA: Rp {it.HargaSatuan.ToString("N0", Id)}");
            sb.AppendLine(sep);
        }

        if (_hardware.PrintRawEscPos(_terminal.PrinterName, ReceiptFormatter.BuildEscPosBytes(sb.ToString(), cutPaper: true), out var err))
        {
            InfoMessage = $"{copies} label '{it.NamaBarang}' dikirim ke printer.";
            return true;
        }

        ErrorMessage = err ?? "Gagal mencetak label harga.";
        return false;
    }
}


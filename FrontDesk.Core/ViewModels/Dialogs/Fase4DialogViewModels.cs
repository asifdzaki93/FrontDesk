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
    [ObservableProperty] private string _portCashDrawer;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Kode pulsa drawer wajib diisi (misal: 27,112,0,64,240).")]
    [NotifyPropertyChangedFor(nameof(DrawerCodeError))]
    private string _drawerCodeCsv;

    [ObservableProperty] private bool _tambahJmlBrgSama;
    [ObservableProperty] private bool _hargaLbhRendah;
    [ObservableProperty] private bool _dualScreenEnabled;
    [ObservableProperty] private bool _alertRetur;
    [ObservableProperty] private bool _touchMode;
    [ObservableProperty] private int _selectedDisplayScaleIndex;

    public string ApiUrlError => GetFieldError(nameof(ApiBaseUrl));
    public string DrawerCodeError => GetFieldError(nameof(DrawerCodeCsv));

    public TerminalSettingsDialogViewModel(IKasirApiClient api, IHardwareBridgeService hardware, TerminalSettings settings)
    {
        _api = api;
        _hardware = hardware;
        _settings = settings;
        InstalledPrinters = hardware.GetInstalledPrinters();

        _apiBaseUrl = settings.ApiBaseUrl;
        _printerName = settings.PrinterName;
        _selectedPaperSizeIndex = settings.ReceiptColumns <= 32 ? 1 : 0;
        _cashierPrinterUsb = settings.CashierPrinterUSB;
        _printerConfirm = settings.PrinterConfirm;
        _portCashDrawer = settings.PortCashDrawer;
        _drawerCodeCsv = string.Join(",", settings.CashDrawerCode);
        _tambahJmlBrgSama = settings.TambahJmlBrgSama;
        _hargaLbhRendah = settings.HargaLbhRendah;
        _dualScreenEnabled = settings.DualScreenEnabled;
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
        _settings.CashierPrinterUSB = CashierPrinterUsb;
        _settings.PrinterConfirm = PrinterConfirm;
        _settings.PortCashDrawer = string.IsNullOrWhiteSpace(PortCashDrawer) ? "USB1" : PortCashDrawer.Trim();
        _settings.CashDrawerCode = parsedCode;
        _settings.TambahJmlBrgSama = TambahJmlBrgSama;
        _settings.HargaLbhRendah = HargaLbhRendah;
        _settings.DualScreenEnabled = DualScreenEnabled;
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

    public PriceTagDialogViewModel(IKasirApiClient api, IHardwareBridgeService hardware, TerminalSettings terminal)
    {
        _api = api;
        _hardware = hardware;
        _terminal = terminal;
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
            var r = await _api.SearchItemsAsync(Query?.Trim() ?? string.Empty, 40, DialogToken);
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


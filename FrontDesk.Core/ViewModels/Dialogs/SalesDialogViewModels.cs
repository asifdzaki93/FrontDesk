using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;

namespace FrontDesk.Core.ViewModels.Dialogs;

// ─── 7. CART LINE EDIT DIALOG VIEWMODEL ──────────────────────────────────────
public sealed partial class CartLineEditDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient? _api;
    private readonly decimal _unitCostInSellUnit;

    public string ItemName { get; }
    public string ItemSubtitle { get; }
    public ObservableCollection<UnitOption> AvailableUnits { get; }
    public bool CanEditPrice { get; }
    public bool CanEditDiscount { get; }
    public bool CanChangeUnit { get; }
    public bool BlockBelowCost { get; }
    public bool IsPrivilegedUser { get; }
    public bool IsTouchMode { get; }

    public string HargaHeader => CanEditPrice ? "Harga Satuan (Rp)" : "Harga Satuan (Terkunci Kebijakan)";
    public string DiscPctHeader => CanEditDiscount ? "Diskon (%)" : "Diskon % (Terkunci)";
    public string DiscRpHeader => CanEditDiscount ? "Diskon (Rp)" : "Diskon Rp (Terkunci)";

    [ObservableProperty] private string _selectedUnitCode;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Range(0.01, 1_000_000.0, ErrorMessage = "Qty harus lebih besar dari 0.")]
    [NotifyPropertyChangedFor(nameof(QtyError))]
    private double _qtyDouble;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Range(0.0, 1_000_000_000.0, ErrorMessage = "Harga satuan tidak boleh negatif.")]
    private double _hargaDouble;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Range(0.0, 100.0, ErrorMessage = "Diskon % harus antara 0% s/d 100%.")]
    [NotifyPropertyChangedFor(nameof(DiscountError))]
    private double _discPctDouble;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Range(0.0, 1_000_000_000.0, ErrorMessage = "Diskon Rp tidak boleh negatif.")]
    private double _discRpDouble;

    [ObservableProperty] private string _previewSubtotalText = "Rp 0";
    [ObservableProperty] private bool _isBelowCostViolation;
    [ObservableProperty] private string _belowCostWarningText = string.Empty;
    [ObservableProperty] private bool _showSupervisorOverrideBox;
    [ObservableProperty] private bool _showAdminBelowCostConfirm;
    [ObservableProperty] private bool _adminConfirmedBelowCost;
    [ObservableProperty] private string _supervisorUsrId = "admin";
    [ObservableProperty] private string _supervisorPassword = string.Empty;
    [ObservableProperty] private bool _isBelowCostAuthorized;
    public string? SupervisorOverrideToken { get; private set; }

    public string QtyError => GetFieldError(nameof(QtyDouble));
    public string DiscountError => GetFieldError(nameof(DiscPctDouble));

    public decimal NewQty { get; private set; }
    public string NewUnit { get; private set; }
    public decimal NewHarga { get; private set; }
    public decimal NewDiscPct { get; private set; }
    public decimal NewDiscRp { get; private set; }

    public CartLineEditDialogViewModel(
        CartItemModel item,
        bool canEditPrice,
        bool canEditDiscount,
        bool isTouchMode = false,
        bool blockBelowCost = false,
        bool isPrivilegedUser = false,
        IKasirApiClient? api = null,
        bool canChangeUnit = true)
    {
        _api = api;
        _unitCostInSellUnit = item.HargaBeli * Math.Max(1m, item.JmlKonversi);
        ItemName = item.NamaBarang;
        ItemSubtitle = $"Kode: {item.KodeBarang}  •  Stok Tersedia: {item.StokAkhir:0.##} {item.SatuanDasar}";
        AvailableUnits = item.AvailableUnits;
        CanEditPrice = canEditPrice;
        CanEditDiscount = canEditDiscount;
        CanChangeUnit = canChangeUnit && item.AvailableUnits.Count > 1;
        BlockBelowCost = blockBelowCost;
        IsPrivilegedUser = isPrivilegedUser;
        IsTouchMode = isTouchMode;

        _selectedUnitCode = item.SatuanJual;
        _qtyDouble = (double)item.Qty;
        _hargaDouble = (double)item.HargaSatuan;
        _discPctDouble = (double)item.DiskonPersen;
        _discRpDouble = (double)item.DiskonNominal;

        NewQty = item.Qty;
        NewUnit = item.SatuanJual;
        NewHarga = item.HargaSatuan;
        NewDiscPct = item.DiskonPersen;
        NewDiscRp = item.DiskonNominal;

        ErrorsChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(QtyError));
            OnPropertyChanged(nameof(DiscountError));
        };

        UpdatePreview();
    }

    private static decimal SafeDec(double d, decimal fallback = 0m) =>
        double.IsNaN(d) || double.IsInfinity(d) ? fallback : Math.Max(0m, Convert.ToDecimal(d));

    partial void OnQtyDoubleChanged(double value) => UpdatePreview();
    partial void OnHargaDoubleChanged(double value) => UpdatePreview();
    partial void OnDiscPctDoubleChanged(double value) => UpdatePreview();
    partial void OnDiscRpDoubleChanged(double value) => UpdatePreview();
    partial void OnAdminConfirmedBelowCostChanged(bool value)
    {
        if (value) ErrorMessage = null;
    }

    public void UpdatePreview()
    {
        decimal q = Math.Max(0.01m, SafeDec(QtyDouble, 1m));
        decimal h = SafeDec(HargaDouble);
        decimal dp = SafeDec(DiscPctDouble);
        decimal dr = SafeDec(DiscRpDouble);
        decimal gross = q * h;
        decimal disc = dr > 0m ? dr : Math.Round(gross * (dp / 100m), 2);
        decimal net = Math.Max(0m, gross - disc);
        PreviewSubtotalText = $"Rp {net.ToString("N0", Id)}";

        decimal unitNet = net / q;
        bool violates = BlockBelowCost && _unitCostInSellUnit > 0m && (unitNet + 0.01m < _unitCostInSellUnit);
        IsBelowCostViolation = violates;
        if (violates)
        {
            BelowCostWarningText = $"Harga neto (Rp {unitNet:N0}) di bawah harga beli (Rp {_unitCostInSellUnit:N0}).";
            ShowAdminBelowCostConfirm = IsPrivilegedUser && !IsBelowCostAuthorized;
            ShowSupervisorOverrideBox = !IsPrivilegedUser && !IsBelowCostAuthorized && _api is not null;
        }
        else
        {
            BelowCostWarningText = string.Empty;
            ShowAdminBelowCostConfirm = false;
            ShowSupervisorOverrideBox = false;
        }
    }

    [RelayCommand]
    public async Task VerifySupervisorOverrideAsync()
    {
        if (_api is null) return;
        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(SupervisorUsrId) || string.IsNullOrWhiteSpace(SupervisorPassword))
        {
            ErrorMessage = "ID dan kata sandi Supervisor wajib diisi.";
            return;
        }

        IsBusy = true;
        try
        {
            var res = await _api.VerifySupervisorDetailAsync(SupervisorUsrId.Trim(), SupervisorPassword, DialogToken);
            if (!res.Success || res.Data is null)
            {
                ErrorMessage = res.Error ?? "Verifikasi Supervisor gagal.";
                return;
            }
            SupervisorOverrideToken = res.Data.OverrideToken;
            IsBelowCostAuthorized = true;
            ShowSupervisorOverrideBox = false;
            SupervisorPassword = string.Empty;
            InfoMessage = $"Otorisasi harga < modal disetujui oleh {res.Data.SupervisorName}.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public bool TryCommit()
    {
        if (!ValidateForm())
            return false;

        UpdatePreview();
        if (IsBelowCostViolation)
        {
            if (IsPrivilegedUser && !AdminConfirmedBelowCost && !IsBelowCostAuthorized)
            {
                ErrorMessage = "Harga neto di bawah modal. Centang persetujuan override atau naikkan harga jual.";
                return false;
            }
            if (!IsPrivilegedUser && !IsBelowCostAuthorized)
            {
                ErrorMessage = _api is not null
                    ? "Harga neto di bawah harga beli. Verifikasi PIN Supervisor terlebih dahulu."
                    : BelowCostWarningText;
                return false;
            }
        }

        NewQty = Math.Max(0.01m, SafeDec(QtyDouble, 1m));
        NewUnit = string.IsNullOrWhiteSpace(SelectedUnitCode) ? NewUnit : SelectedUnitCode;
        NewHarga = SafeDec(HargaDouble);
        NewDiscPct = SafeDec(DiscPctDouble);
        NewDiscRp = SafeDec(DiscRpDouble);
        return true;
    }
}

// ─── 8. RETURN SALE DIALOG VIEWMODEL ─────────────────────────────────────────
public sealed partial class ReturnLineItemVm : ObservableObject
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly Action _onChanged;

    public ReturnableLineDto Dto { get; }
    public bool CanReturn => Dto.MaxRetur > 0m;
    public double MaxReturDouble => Math.Max(1.0, (double)Dto.MaxRetur);
    public string TitleText => $"{Dto.NamaBarang} ({Dto.KodeBarang})";
    public string MetaText => $"Dibeli: {Dto.QtyBeli:0.##} {Dto.Satuan}  •  Sudah Retur: {Dto.JmlRetur:0.##}  •  Bisa Diretur: {Dto.MaxRetur:0.##}";
    public string PriceText => $"Rp {Dto.HargaJual.ToString("N0", Id)}";

    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private double _qtyDouble = 1.0;

    public decimal EffectiveQty =>
        double.IsNaN(QtyDouble) || double.IsInfinity(QtyDouble)
            ? 1m
            : Math.Clamp(Convert.ToDecimal(QtyDouble), 1m, Math.Max(1m, Dto.MaxRetur));

    public ReturnLineItemVm(ReturnableLineDto dto, Action onChanged)
    {
        Dto = dto;
        _onChanged = onChanged;
    }

    partial void OnIsCheckedChanged(bool value) => _onChanged();
    partial void OnQtyDoubleChanged(double value) => _onChanged();
}

public sealed partial class ReturnSaleDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly string _storeName;
    private readonly string _cashierName;
    private readonly int _columns;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Nomor faktur asal wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(NoRefError))]
    private string _noRefInput = string.Empty;

    [ObservableProperty] private string _bannerTitle = "Scan atau Ketik Nomor Faktur";
    [ObservableProperty] private string _bannerSubtitle = "Pilih item yang dikembalikan pelanggan untuk memulihkan stok & Kartu Stok otomatis.";
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private string _emptyTitle = "Belum Ada Item Dimuat";
    [ObservableProperty] private string _emptySubtitle = "Masukkan nomor faktur penjualan di atas lalu tekan Enter.";
    [ObservableProperty] private int _selectedMetodeIndex;
    [ObservableProperty] private string _keterangan = string.Empty;
    [ObservableProperty] private string _totalReturText = "Rp 0";

    public string NoRefError => GetFieldError(nameof(NoRefInput));
    public IReadOnlyList<string> MetodeOptions { get; } = ["Tukar Uang", "Tukar Barang", "Potong Piutang"];
    public ObservableCollection<ReturnLineItemVm> Rows { get; } = [];

    public string? CreatedReturnNotrans { get; private set; }
    public string ReturnSummaryText { get; private set; } = string.Empty;
    public bool IsExchangeGoods { get; private set; }

    public ReturnSaleDialogViewModel(IKasirApiClient api, string storeName = "SIMPOS", string cashierName = "Kasir", int columns = 40)
    {
        _api = api;
        _storeName = storeName;
        _cashierName = cashierName;
        _columns = columns;
        ErrorsChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NoRefInput))
                OnPropertyChanged(nameof(NoRefError));
        };
    }

    [RelayCommand]
    public async Task LoadInvoiceAsync()
    {
        ClearMessages();
        Rows.Clear();

        var no = NoRefInput?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(no))
        {
            ValidateProperty(NoRefInput, nameof(NoRefInput));
            return;
        }

        IsBusy = true;
        try
        {
            var res = await _api.GetReturnableInvoiceAsync(no, DialogToken);
            if (!res.Success || res.Data is null || res.Data.Items.Count == 0)
            {
                IsEmpty = true;
                EmptyTitle = "Nota Tidak Ditemukan";
                EmptySubtitle = res.Error ?? "Periksa kembali nomor faktur yang dimasukkan.";
                Recalculate();
                return;
            }

            var h = res.Data.Header;
            BannerTitle = $"Faktur {h.Notrans}  •  Pelanggan: {h.NamaPelanggan}";
            BannerSubtitle = $"Tanggal: {h.Tanggal}  •  Cara Bayar: {h.CaraBayar}  •  Status: {(h.StatusTerbayar == 1 ? "Lunas" : "Belum Lunas / Kredit")}";
            if (h.StatusTerbayar == 0)
                SelectedMetodeIndex = 2;

            foreach (var line in res.Data.Items)
                Rows.Add(new ReturnLineItemVm(line, Recalculate));

            IsEmpty = Rows.Count == 0;
            Recalculate();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void Recalculate()
    {
        decimal tot = Rows.Where(r => r.IsChecked).Sum(r => r.EffectiveQty * r.Dto.HargaJual);
        TotalReturText = $"Rp {tot.ToString("N0", Id)}";
    }

    public Task<bool> SubmitAsync() => ExecuteGuardedAsync(async ct =>
    {
        if (!ValidateForm())
            return false;

        var selected = Rows.Where(r => r.IsChecked)
            .Select(r => (r.Dto.KodeBarang, Qty: r.EffectiveQty, r.Dto.NamaBarang, r.Dto.HargaJual))
            .ToList();

        if (selected.Count == 0)
        {
            ErrorMessage = "Centang minimal 1 item untuk diretur.";
            return false;
        }

        int mIdx = Math.Clamp(SelectedMetodeIndex, 0, MetodeOptions.Count - 1);
        string metode = MetodeOptions[mIdx];
        var payload = new
        {
            noRefPenjualan = NoRefInput.Trim(),
            metodeRefund = metode,
            keterangan = Keterangan?.Trim() ?? string.Empty,
            items = selected.Select(x => new { kodeBarang = x.KodeBarang, qty = x.Qty }).ToList()
        };

        var res = await _api.CreateSaleReturnAsync(payload, ct);
        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal memproses retur penjualan.";
            return false;
        }

        CreatedReturnNotrans = res.Data;
        IsExchangeGoods = metode.Equals("Tukar Barang", StringComparison.OrdinalIgnoreCase);
        decimal total = selected.Sum(s => s.Qty * s.HargaJual);
        ReturnSummaryText = ReceiptFormatter.FormatReturnReceiptText(
            _storeName,
            CreatedReturnNotrans ?? "-",
            NoRefInput.Trim(),
            metode,
            _cashierName,
            selected.Select(s => (s.NamaBarang, s.Qty, s.HargaJual)),
            total,
            Keterangan?.Trim(),
            _columns);
        return true;
    });
}

// ─── 9. REPRINT WITH PREVIEW DIALOG VIEWMODEL ────────────────────────────────
public sealed class ReprintSaleRowVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public string Notrans { get; }
    public string MetaText { get; }
    public string TotalText { get; }

    public ReprintSaleRowVm(string notrans, string tanggal, string pelanggan, decimal total)
    {
        Notrans = notrans;
        MetaText = $"{tanggal}  •  {pelanggan}";
        TotalText = $"Rp {total.ToString("N0", Id)}";
    }
}

public sealed partial class ReprintWithPreviewDialogViewModel : DialogViewModelBase
{
    private readonly IKasirApiClient _api;
    private readonly int _columns;
    private CancellationTokenSource? _previewCts;

    [ObservableProperty] private DateTimeOffset _fromDate = DateTimeOffset.Now.AddDays(-7);
    [ObservableProperty] private DateTimeOffset _toDate = DateTimeOffset.Now;
    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private ReprintSaleRowVm? _selectedRow;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private string _previewText = "Pilih transaksi di sebelah kiri untuk melihat preview struk.";

    public ObservableCollection<ReprintSaleRowVm> Rows { get; } = [];
    public string? CommittedNotrans { get; private set; }

    public ReprintWithPreviewDialogViewModel(IKasirApiClient api, int columns)
    {
        _api = api;
        _columns = columns;
    }

    partial void OnSelectedRowChanged(ReprintSaleRowVm? value)
    {
        _ = LoadPreviewAsync(value);
    }

    [RelayCommand]
    public async Task SearchAsync()
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var res = await _api.SearchSalesByDateAsync(Query?.Trim(), FromDate.DateTime, ToDate.DateTime, 60, DialogToken);
            Rows.Clear();
            if (res.Success && res.Data is not null)
            {
                foreach (var x in res.Data)
                    Rows.Add(new ReprintSaleRowVm(x.Notrans, x.Tanggal, x.Pelanggan, x.Total));
            }
            else if (!res.Success && !string.IsNullOrWhiteSpace(res.Error))
            {
                ErrorMessage = res.Error;
            }

            IsEmpty = Rows.Count == 0;
            SelectedRow = Rows.FirstOrDefault();
            if (IsEmpty)
                PreviewText = "Tidak ada transaksi pada filter tanggal ini.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadPreviewAsync(ReprintSaleRowVm? row)
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        if (row is null) return;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(DialogToken);
        _previewCts = linked;
        try
        {
            var rec = await _api.GetReceiptPayloadAsync(row.Notrans, linked.Token);
            if (linked.Token.IsCancellationRequested) return;
            if (rec.Success && rec.Data is not null)
                PreviewText = ReceiptFormatter.FormatSalesReceiptText(rec.Data, _columns);
            else
                PreviewText = rec.Error ?? "Gagal memuat preview struk.";
        }
        finally
        {
            if (_previewCts == linked)
                _previewCts = null;
        }
    }

    public void CommitSelection()
    {
        if (SelectedRow is not null)
            CommittedNotrans = SelectedRow.Notrans;
    }

    public override void Dispose()
    {
        _previewCts?.Cancel();
        _previewCts?.Dispose();
        base.Dispose();
    }
}


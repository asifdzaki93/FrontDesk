using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FrontDesk.Core.Contracts;
using FrontDesk.Core.Logic;
using FrontDesk.Core.Models;

namespace FrontDesk.Core.ViewModels.Dialogs;

// ─── 14. MEMBER POINTS DIALOG VIEWMODEL ──────────────────────────────────────
public sealed class LoyaltyHistoryRowVm
{
    public string Jenis { get; }
    public string TitleText { get; }
    public string MetaText { get; }
    public string NilaiText { get; }

    public LoyaltyHistoryRowVm(LoyaltyHistoryRow row)
    {
        Jenis = row.Jenis;
        TitleText = string.IsNullOrWhiteSpace(row.Keterangan) ? row.Notrans : row.Keterangan;
        MetaText = $"{row.Tanggal}  •  {row.Notrans}";
        NilaiText = $"{row.Nilai:N0}";
    }
}

public sealed partial class MemberPointsDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly CustomerStatusModel _customer;
    private readonly decimal _nilaiPerPoin;

    public string DialogTitle { get; }
    public string MemberMetaText { get; }
    public bool CanAdjustPoints { get; }
    public ObservableCollection<LoyaltyHistoryRowVm> HistoryRows { get; } = [];

    [ObservableProperty] private string _summaryPointsText = string.Empty;
    [ObservableProperty] private bool _isHistoryEmpty;
    [ObservableProperty] private double _newPointsDouble;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Alasan koreksi audit wajib diisi.")]
    [NotifyPropertyChangedFor(nameof(AdjustReasonError))]
    private string _adjustReason = string.Empty;

    public string AdjustReasonError => GetFieldError(nameof(AdjustReason));
    public bool PointsAdjusted { get; private set; }
    public bool RequestOpenRedeemPoints { get; set; }

    public MemberPointsDialogViewModel(IKasirApiClient api, CustomerStatusModel customer, decimal nilaiPerPoin, bool canAdjustPoints = false)
    {
        _api = api;
        _customer = customer;
        _nilaiPerPoin = nilaiPerPoin;
        CanAdjustPoints = canAdjustPoints;
        DialogTitle = $"Cek & Riwayat Poin — {customer.NamaPelanggan}";
        MemberMetaText = $"{customer.KodePelanggan}  •  {customer.PLevel}  •  Expired: {customer.Expired ?? "-"}";
        _newPointsDouble = customer.Poin;
        RefreshSummaryText(customer.Poin);
        ErrorsChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AdjustReason))
                OnPropertyChanged(nameof(AdjustReasonError));
        };
    }

    private void RefreshSummaryText(int poin)
    {
        SummaryPointsText = $"{poin:N0} Poin  (≈ Rp {(poin * _nilaiPerPoin).ToString("N0", Id)})";
    }

    public async Task LoadHistoryAsync()
    {
        IsBusy = true;
        try
        {
            var res = await _api.GetCustomerLoyaltyHistoryAsync(_customer.KodePelanggan, DialogToken);
            HistoryRows.Clear();
            if (res.Success && res.Data is not null)
            {
                foreach (var x in res.Data)
                    HistoryRows.Add(new LoyaltyHistoryRowVm(x));
            }
            IsHistoryEmpty = HistoryRows.Count == 0;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public Task SaveAdjustmentAsync() => ExecuteGuardedAsync(async ct =>
    {
        if (!ValidateForm())
            return false;

        int np = double.IsNaN(NewPointsDouble) || double.IsInfinity(NewPointsDouble)
            ? _customer.Poin
            : Math.Max(0, (int)Math.Round(NewPointsDouble));

        var ar = await _api.AdjustCustomerPointsAsync(_customer.KodePelanggan, np, AdjustReason.Trim(), ct);
        if (!ar.Success)
        {
            ErrorMessage = ar.Error ?? "Gagal menyimpan koreksi poin.";
            return false;
        }

        _customer.Poin = np;
        PointsAdjusted = true;
        RefreshSummaryText(np);
        InfoMessage = $"Saldo poin berhasil dikoreksi menjadi {np:N0}.";
        await LoadHistoryAsync();
        return true;
    });
}

// ─── 15. REDEEM POINTS DIALOG VIEWMODEL ──────────────────────────────────────
public sealed class RewardItemRowVm
{
    public RewardItemDto Dto { get; }
    public string NamaBarang => Dto.NamaBarang;
    public string KodeBarang => Dto.KodeBarang;
    public string StokBadge => $"Stok {Dto.StokAkhir:0.##}";
    public string PoinBadge => $"{Dto.PoinPenukaran} Poin";

    public RewardItemRowVm(RewardItemDto dto) => Dto = dto;
}

public sealed class RedeemCartLineVm
{
    public RewardItemDto Item { get; }
    public decimal Qty { get; }
    public string SummaryLabel => $"{Item.NamaBarang} ×{Qty:0.##} ({Item.PoinPenukaran * Qty:0} poin)";

    public RedeemCartLineVm(RewardItemDto item, decimal qty)
    {
        Item = item;
        Qty = qty;
    }
}

public sealed partial class RedeemPointsDialogViewModel : DialogViewModelBase
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    private readonly IKasirApiClient _api;
    private readonly CustomerStatusModel _customer;
    private readonly decimal _nilaiPerPoin;
    private readonly string _gudang;
    private readonly IHardwareBridgeService? _hardware;
    private readonly TerminalSettings? _terminal;
    private readonly string _storeName;

    public string DialogTitle { get; }
    public string BannerSubtitle { get; }
    public ObservableCollection<RewardItemRowVm> RewardItems { get; } = [];
    public ObservableCollection<RedeemCartLineVm> CartLines { get; } = [];

    [ObservableProperty] private string _bannerTitle = string.Empty;
    [ObservableProperty] private RewardItemRowVm? _selectedReward;
    [ObservableProperty] private bool _isRewardsEmpty;
    [ObservableProperty] private double _qtyDouble = 1.0;

    [ObservableProperty] private double _poinVoucherDouble = 10.0;
    [ObservableProperty] private double _nilaiVoucherDouble;
    [ObservableProperty] private double _masaHariDouble = 30.0;
    [ObservableProperty] private string _voucherPreviewText = string.Empty;
    [ObservableProperty] private bool _shouldPrint = true;

    public string? ResultMessage { get; private set; }

    public RedeemPointsDialogViewModel(
        IKasirApiClient api,
        CustomerStatusModel customer,
        decimal nilaiPerPoin,
        string gudang = "GD01",
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        _api = api;
        _customer = customer;
        _nilaiPerPoin = nilaiPerPoin;
        _gudang = gudang;
        _hardware = hardware;
        _terminal = terminal;
        _storeName = storeName;

        DialogTitle = $"Tukar Poin Member [Ctrl+T] — {customer.NamaPelanggan}";
        _bannerTitle = $"Saldo Poin Tersedia: {customer.Poin:N0} Poin";
        BannerSubtitle = $"Nilai konversi: Rp {nilaiPerPoin.ToString("N0", Id)} / poin  •  Gudang: {gudang}";
        UpdateVoucherPreview();
    }

    private static string FormatRp(decimal v) => $"Rp {v.ToString("N0", Id)}";

    partial void OnPoinVoucherDoubleChanged(double value) => UpdateVoucherPreview();
    partial void OnNilaiVoucherDoubleChanged(double value) => UpdateVoucherPreview();

    private void UpdateVoucherPreview()
    {
        int pts = double.IsNaN(PoinVoucherDouble) || double.IsInfinity(PoinVoucherDouble) ? 0 : Math.Max(0, (int)Math.Round(PoinVoucherDouble));
        decimal nom = double.IsNaN(NilaiVoucherDouble) || double.IsInfinity(NilaiVoucherDouble) ? 0m : Math.Max(0m, Convert.ToDecimal(NilaiVoucherDouble));
        decimal eff = nom > 0m ? nom : pts * _nilaiPerPoin;
        VoucherPreviewText = $"Estimasi Voucher: {FormatRp(eff)}  •  Sisa Poin Member: {Math.Max(0, _customer.Poin - pts):N0} poin";
    }

    public async Task LoadRewardsAsync()
    {
        IsBusy = true;
        try
        {
            var res = await _api.GetRewardItemsAsync("poin", ct: DialogToken);
            RewardItems.Clear();
            if (res.Success && res.Data is not null)
            {
                foreach (var x in res.Data)
                    RewardItems.Add(new RewardItemRowVm(x));
            }
            IsRewardsEmpty = RewardItems.Count == 0;
            SelectedReward = RewardItems.FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void AddToCart()
    {
        if (SelectedReward is null) return;
        decimal q = double.IsNaN(QtyDouble) || double.IsInfinity(QtyDouble) ? 1m : Math.Max(1m, Convert.ToDecimal(QtyDouble));
        CartLines.Add(new RedeemCartLineVm(SelectedReward.Dto, q));
    }

    public void RemoveCartLine(RedeemCartLineVm line) => CartLines.Remove(line);

    [RelayCommand]
    public Task RedeemItemsAsync() => ExecuteGuardedAsync(async ct =>
    {
        ClearMessages();
        if (CartLines.Count == 0)
            AddToCart();
        if (CartLines.Count == 0)
        {
            ErrorMessage = "Pilih minimal 1 barang hadiah poin.";
            return false;
        }

        int totalPts = (int)CartLines.Sum(x => x.Item.PoinPenukaran * x.Qty);
        if (totalPts > _customer.Poin)
        {
            ErrorMessage = $"Total poin dibutuhkan ({totalPts:N0}) melebihi saldo poin member ({_customer.Poin:N0}).";
            return false;
        }

        var res = await _api.RedeemPointsForItemsAsync(new
        {
            kodePelanggan = _customer.KodePelanggan,
            kodeGudang = _gudang,
            keterangan = "Penukaran Poin FrontDesk",
            items = CartLines.Select(x => new
            {
                kodeBarang = x.Item.KodeBarang,
                jml = x.Qty,
                poinTukar = x.Item.PoinPenukaran,
                nilai = x.Item.HrgJual
            }).ToList()
        }, ct);

        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal menukar poin.";
            return false;
        }

        string? printWarn = null;
        if (ShouldPrint && _hardware is not null && _terminal is not null)
        {
            var txt = ReceiptFormatter.FormatPointRedeemReceiptText(
                _storeName,
                res.Data ?? "-",
                _customer.NamaPelanggan,
                totalPts,
                null,
                CartLines.Select(x => (x.Item.NamaBarang, x.Qty, x.Item.PoinPenukaran)),
                _terminal.ReceiptColumns);
            if (!_hardware.PrintRawEscPos(_terminal.PrinterName, ReceiptFormatter.BuildEscPosBytes(txt), out var printErr))
                printWarn = printErr ?? "Printer struk penukaran poin gagal mencetak.";
        }

        _customer.Poin = Math.Max(0, _customer.Poin - totalPts);
        BannerTitle = $"Saldo Poin Tersedia: {_customer.Poin:N0} Poin";
        UpdateVoucherPreview();

        ResultMessage = $"Penukaran poin berhasil ({res.Data}).";
        if (!string.IsNullOrWhiteSpace(printWarn))
            ErrorMessage = $"{ResultMessage} (Cetak gagal: {printWarn})";
        else
            InfoMessage = ResultMessage;

        CartLines.Clear();
        return true;
    });

    [RelayCommand]
    public Task RedeemVoucherAsync() => ExecuteGuardedAsync(async ct =>
    {
        ClearMessages();
        int pts = double.IsNaN(PoinVoucherDouble) || double.IsInfinity(PoinVoucherDouble) ? 0 : Math.Max(0, (int)Math.Round(PoinVoucherDouble));
        if (pts <= 0)
        {
            ErrorMessage = "Jumlah poin yang ditukar harus > 0.";
            return false;
        }
        if (pts > _customer.Poin)
        {
            ErrorMessage = $"Poin ditukar ({pts:N0}) melebihi saldo poin member ({_customer.Poin:N0}).";
            return false;
        }

        decimal nom = double.IsNaN(NilaiVoucherDouble) || double.IsInfinity(NilaiVoucherDouble) ? 0m : Math.Max(0m, Convert.ToDecimal(NilaiVoucherDouble));
        int days = double.IsNaN(MasaHariDouble) || double.IsInfinity(MasaHariDouble) ? 30 : Math.Clamp((int)Math.Round(MasaHariDouble), 1, 365);

        var res = await _api.RedeemPointsForVoucherAsync(new
        {
            kodePelanggan = _customer.KodePelanggan,
            poinTukar = pts,
            nilaiVoucher = nom,
            masaBerlakuHari = days
        }, ct);

        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal menerbitkan voucher poin.";
            return false;
        }

        string? printWarn = null;
        if (ShouldPrint && _hardware is not null && _terminal is not null)
        {
            var txt = ReceiptFormatter.FormatPointRedeemReceiptText(
                _storeName,
                res.Data.KodeVoucher,
                _customer.NamaPelanggan,
                pts,
                $"Voucher: {res.Data.KodeVoucher}\nNilai: {FormatRp(res.Data.Nilai)}\ns/d: {res.Data.TglAkhir}",
                [],
                _terminal.ReceiptColumns);
            if (!_hardware.PrintRawEscPos(_terminal.PrinterName, ReceiptFormatter.BuildEscPosBytes(txt), out var printErr))
                printWarn = printErr ?? "Printer voucher gagal mencetak.";
        }

        _customer.Poin = res.Data.SisaPoin;
        BannerTitle = $"Saldo Poin Tersedia: {_customer.Poin:N0} Poin";
        UpdateVoucherPreview();

        ResultMessage = $"Voucher {res.Data.KodeVoucher} ({FormatRp(res.Data.Nilai)}) aktif s/d {res.Data.TglAkhir}. Sisa poin: {res.Data.SisaPoin}.";
        if (!string.IsNullOrWhiteSpace(printWarn))
            ErrorMessage = $"{ResultMessage} (Cetak gagal: {printWarn})";
        else
            InfoMessage = ResultMessage;

        return true;
    });
}

// ─── 16. GIVE GIFT DIALOG VIEWMODEL ──────────────────────────────────────────
public sealed class GiftItemRowVm
{
    public RewardItemDto Dto { get; }
    public string NamaBarang => Dto.NamaBarang;
    public string MetaText => $"{Dto.KodeBarang} • {Dto.Satuan}";
    public string StokBadge => $"Stok {Dto.StokAkhir:0.##}";

    public GiftItemRowVm(RewardItemDto dto) => Dto = dto;
}

public sealed class GiftCartLineVm
{
    public RewardItemDto Item { get; }
    public decimal Qty { get; }
    public string SummaryLabel => $"{Item.NamaBarang} ×{Qty:0.##}";

    public GiftCartLineVm(RewardItemDto item, decimal qty)
    {
        Item = item;
        Qty = qty;
    }
}

public sealed partial class GiveGiftDialogViewModel : DialogViewModelBase
{
    private readonly IKasirApiClient _api;
    private readonly CustomerStatusModel _customer;
    private readonly string _gudang;
    private readonly IHardwareBridgeService? _hardware;
    private readonly TerminalSettings? _terminal;
    private readonly string _storeName;

    public string DialogTitle { get; }
    public bool IsBirthdayToday { get; }
    public string BirthdayTitle { get; }
    public string BirthdaySubtitle { get; }

    public ObservableCollection<GiftItemRowVm> Items { get; } = [];
    public ObservableCollection<GiftCartLineVm> CartLines { get; } = [];

    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private GiftItemRowVm? _selectedItem;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private double _qtyDouble = 1.0;
    [ObservableProperty] private string _keterangan = "Hadiah Member";
    [ObservableProperty] private bool _shouldPrint = true;

    public string? CreatedGiftNotrans { get; private set; }

    public GiveGiftDialogViewModel(
        IKasirApiClient api,
        CustomerStatusModel customer,
        string gudang = "GD01",
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        _api = api;
        _customer = customer;
        _gudang = gudang;
        _hardware = hardware;
        _terminal = terminal;
        _storeName = storeName;

        DialogTitle = $"Pemberian Hadiah — {customer.NamaPelanggan}";
        IsBirthdayToday = customer.IsBirthdayToday;
        BirthdayTitle = $"Selamat Ulang Tahun ke-{customer.Age}!";
        BirthdaySubtitle = $"Berikan hadiah spesial untuk {customer.NamaPelanggan}.";
        if (IsBirthdayToday)
            _keterangan = $"Hadiah Ulang Tahun ke-{customer.Age}";
    }

    [RelayCommand]
    public async Task SearchAsync()
    {
        IsBusy = true;
        try
        {
            var res = await _api.GetRewardItemsAsync("hadiah", Query?.Trim(), DialogToken);
            Items.Clear();
            if (res.Success && res.Data is not null)
            {
                foreach (var x in res.Data)
                    Items.Add(new GiftItemRowVm(x));
            }
            IsEmpty = Items.Count == 0;
            SelectedItem = Items.FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    public bool TryAddSelectedToCart()
    {
        if (SelectedItem is null) return false;
        if (SelectedItem.Dto.StokAkhir <= 0m)
        {
            ErrorMessage = $"Stok '{SelectedItem.NamaBarang}' sedang kosong.";
            return false;
        }
        ErrorMessage = null;
        decimal q = double.IsNaN(QtyDouble) || double.IsInfinity(QtyDouble) ? 1m : Math.Max(1m, Convert.ToDecimal(QtyDouble));
        CartLines.Add(new GiftCartLineVm(SelectedItem.Dto, q));
        return true;
    }

    public void RemoveCartLine(GiftCartLineVm line) => CartLines.Remove(line);

    public Task<bool> SubmitAsync() => ExecuteGuardedAsync(async ct =>
    {
        if (CartLines.Count == 0)
            TryAddSelectedToCart();
        if (CartLines.Count == 0)
        {
            if (!HasError)
                ErrorMessage = "Pilih minimal 1 barang hadiah.";
            return false;
        }

        var res = await _api.GiveGiftAsync(new
        {
            kodePelanggan = _customer.KodePelanggan,
            kodeGudang = _gudang,
            keterangan = Keterangan?.Trim() ?? string.Empty,
            items = CartLines.Select(x => new
            {
                kodeBarang = x.Item.KodeBarang,
                jml = x.Qty,
                poinTukar = 0,
                nilai = x.Item.HrgJual
            }).ToList()
        }, ct);

        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal menyimpan pemberian hadiah.";
            return false;
        }

        CreatedGiftNotrans = res.Data;
        if (ShouldPrint && _hardware is not null && _terminal is not null)
        {
            var txt = ReceiptFormatter.FormatGiftReceiptText(
                _storeName,
                CreatedGiftNotrans ?? "-",
                _customer.NamaPelanggan,
                Keterangan?.Trim() ?? string.Empty,
                CartLines.Select(x => (x.Item.NamaBarang, x.Qty)),
                _terminal.ReceiptColumns);
            _hardware.PrintRawEscPos(_terminal.PrinterName, ReceiptFormatter.BuildEscPosBytes(txt), out _);
        }
        return true;
    });
}

// ─── 17. INTERNAL USAGE DIALOG VIEWMODEL ─────────────────────────────────────
public sealed class InternalUsageLineVm
{
    public string Kode { get; }
    public string Nama { get; }
    public decimal Qty { get; }
    public string SummaryLabel => $"{Nama} ({Kode})  •  Qty: {Qty:0.##}";

    public InternalUsageLineVm(string kode, string nama, decimal qty)
    {
        Kode = kode;
        Nama = nama;
        Qty = qty;
    }
}

public sealed partial class InternalUsageDialogViewModel : DialogViewModelBase
{
    private readonly IKasirApiClient _api;
    private readonly string _gudang;
    private readonly IHardwareBridgeService? _hardware;
    private readonly TerminalSettings? _terminal;
    private readonly string _storeName;

    public string BannerTitle { get; }
    public ObservableCollection<InternalUsageLineVm> Lines { get; } = [];

    [ObservableProperty] private string _kodeInput = string.Empty;
    [ObservableProperty] private double _qtyDouble = 1.0;
    [ObservableProperty] private bool _isLinesEmpty = true;
    [ObservableProperty] private string _keterangan = string.Empty;
    [ObservableProperty] private bool _shouldPrint = true;

    public string? CreatedNotrans { get; private set; }

    public InternalUsageDialogViewModel(
        IKasirApiClient api,
        string gudang = "GD01",
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        _api = api;
        _gudang = gudang;
        _hardware = hardware;
        _terminal = terminal;
        _storeName = storeName;
        BannerTitle = $"Pemakaian Operasional Gudang {gudang}";
    }

    [RelayCommand]
    public async Task AddItemAsync()
    {
        var code = KodeInput?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(code)) return;

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            decimal qty = double.IsNaN(QtyDouble) || double.IsInfinity(QtyDouble) ? 1m : Math.Max(1m, Convert.ToDecimal(QtyDouble));
            var q = await _api.QuoteItemAsync(code, qty, ct: DialogToken);
            if (!q.Success || q.Data is null)
            {
                ErrorMessage = q.Error ?? $"Barang '{code}' tidak ditemukan.";
                return;
            }

            Lines.Add(new InternalUsageLineVm(q.Data.KodeBarang, q.Data.NamaBarang, qty));
            IsLinesEmpty = Lines.Count == 0;
            KodeInput = string.Empty;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void RemoveLine(InternalUsageLineVm line)
    {
        Lines.Remove(line);
        IsLinesEmpty = Lines.Count == 0;
    }

    public Task<bool> SubmitAsync() => ExecuteGuardedAsync(async ct =>
    {
        if (Lines.Count == 0)
        {
            ErrorMessage = "Tambahkan minimal 1 barang yang dipakai.";
            return false;
        }

        var res = await _api.CreateInternalUsageAsync(new
        {
            kodeGudang = _gudang,
            keterangan = string.IsNullOrWhiteSpace(Keterangan) ? "Pemakaian Internal" : Keterangan.Trim(),
            items = Lines.Select(x => new { kodeBarang = x.Kode, qty = x.Qty }).ToList()
        }, ct);

        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal menyimpan pemakaian internal.";
            return false;
        }

        CreatedNotrans = res.Data;
        if (ShouldPrint && _hardware is not null && _terminal is not null)
        {
            var txt = ReceiptFormatter.FormatInternalUsageText(
                _storeName,
                CreatedNotrans ?? "-",
                Keterangan?.Trim() ?? string.Empty,
                Lines.Select(x => (x.Kode, x.Nama, x.Qty)),
                _terminal.ReceiptColumns);
            _hardware.PrintRawEscPos(_terminal.PrinterName, ReceiptFormatter.BuildEscPosBytes(txt), out _);
        }
        return true;
    });
}

// ─── 18. SERVICE ORDERS DIALOG VIEWMODEL ─────────────────────────────────────
public sealed class ServiceOrderRowVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public ServiceOrderRow Row { get; }
    public string TitleText => $"{Row.Notrans} — {Row.Pelanggan}";
    public string MetaText => $"{Row.TglTerima}  •  {Row.Keterangan}";
    public string StatusBadge => Row.Status;
    public string PaymentBadge => Row.StatusTerbayar == 1 ? "Lunas" : "Cicilan";
    public string AmountText => $"Rp {Row.JmlBayar.ToString("N0", Id)}";

    public ServiceOrderRowVm(ServiceOrderRow row) => Row = row;
}

public sealed class ServiceInstallmentRowVm
{
    private static readonly CultureInfo Id = CultureInfo.GetCultureInfo("id-ID");
    public ServiceInstallmentRow Row { get; }
    public string TitleText => $"Termin #{Row.CicilanKe}";
    public string MetaText => $"Jatuh Tempo: {Row.TglSetor}";
    public string StatusBadge => Row.Terbayar == 1 ? "Lunas" : "Belum Lunas";
    public string AmountText => $"Rp {Row.JmlBayar.ToString("N0", Id)}";

    public ServiceInstallmentRowVm(ServiceInstallmentRow row) => Row = row;
}

public sealed partial class ServiceOrdersDialogViewModel : DialogViewModelBase
{
    private readonly IKasirApiClient _api;
    private readonly IHardwareBridgeService? _hardware;
    private readonly TerminalSettings? _terminal;
    private readonly string _storeName;

    public IReadOnlyList<string> StatusOptions { get; } = ["Proses", "Selesai", "Diambil"];
    public ObservableCollection<ServiceCatalogRow> ServiceCatalog { get; } = [];
    public ObservableCollection<ServiceOrderRowVm> Orders { get; } = [];
    public ObservableCollection<ServiceInstallmentRowVm> Installments { get; } = [];

    // Tab 1: New Order
    [ObservableProperty] private ServiceCatalogRow? _selectedService;
    [ObservableProperty] private string _customerCode = "Tunai";
    [ObservableProperty] private string _customerName = "Tunai";
    [ObservableProperty] private double _biayaDouble;
    [ObservableProperty] private double _qtyDouble = 1.0;
    [ObservableProperty] private double _diskonDouble;
    [ObservableProperty] private double _dpDouble;
    [ObservableProperty] private double _cicilanDouble;
    [ObservableProperty] private DateTimeOffset _tglSelesai = DateTimeOffset.Now.AddDays(3);
    [ObservableProperty] private string _keterangan = string.Empty;

    // Tab 2: Update Status
    [ObservableProperty] private ServiceOrderRowVm? _selectedOrder;
    [ObservableProperty] private bool _isOrdersEmpty;
    [ObservableProperty] private string _selectedStatusUpdate = "Selesai";
    [ObservableProperty] private double _editBiayaDouble;
    [ObservableProperty] private string _editKeterangan = string.Empty;

    // Tab 3: Installments
    [ObservableProperty] private ServiceInstallmentRowVm? _selectedInstallment;
    [ObservableProperty] private bool _isInstallmentsEmpty = true;
    [ObservableProperty] private double _instPotonganDouble;
    [ObservableProperty] private double _instDendaDouble;
    [ObservableProperty] private string _instKeterangan = "Bayar via FrontDesk";

    [ObservableProperty] private bool _shouldPrint = true;

    public ServiceOrdersDialogViewModel(
        IKasirApiClient api,
        CustomerStatusModel? currentCustomer = null,
        IHardwareBridgeService? hardware = null,
        TerminalSettings? terminal = null,
        string storeName = "SIMPOS")
    {
        _api = api;
        _hardware = hardware;
        _terminal = terminal;
        _storeName = storeName;
        var cust = currentCustomer ?? new CustomerStatusModel();
        _customerCode = cust.KodePelanggan;
        _customerName = cust.NamaPelanggan;
    }

    private static decimal SafeDec(double d) =>
        double.IsNaN(d) || double.IsInfinity(d) ? 0m : Math.Max(0m, Convert.ToDecimal(d));

    partial void OnSelectedServiceChanged(ServiceCatalogRow? value)
    {
        if (value is not null)
            BiayaDouble = (double)value.Biaya;
    }

    partial void OnSelectedOrderChanged(ServiceOrderRowVm? value)
    {
        if (value is not null)
        {
            EditBiayaDouble = (double)value.Row.JmlBayar;
            EditKeterangan = value.Row.Keterangan;
        }
        _ = LoadInstallmentsAsync(value);
    }

    public async Task LoadAllAsync()
    {
        IsBusy = true;
        try
        {
            var cat = await _api.GetServiceCatalogAsync(DialogToken);
            ServiceCatalog.Clear();
            if (cat.Success && cat.Data is not null)
            {
                foreach (var c in cat.Data)
                    ServiceCatalog.Add(c);
            }
            SelectedService ??= ServiceCatalog.FirstOrDefault();

            var ord = await _api.GetServiceOrdersAsync(DialogToken);
            Orders.Clear();
            if (ord.Success && ord.Data is not null)
            {
                foreach (var o in ord.Data)
                    Orders.Add(new ServiceOrderRowVm(o));
            }
            IsOrdersEmpty = Orders.Count == 0;
            SelectedOrder = Orders.FirstOrDefault();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadInstallmentsAsync(ServiceOrderRowVm? ordVm)
    {
        Installments.Clear();
        if (ordVm is null)
        {
            IsInstallmentsEmpty = true;
            return;
        }

        var res = await _api.GetServiceInstallmentsAsync(ordVm.Row.Notrans, DialogToken);
        if (res.Success && res.Data is not null)
        {
            foreach (var inst in res.Data)
                Installments.Add(new ServiceInstallmentRowVm(inst));
        }
        IsInstallmentsEmpty = Installments.Count == 0;
        SelectedInstallment = Installments.FirstOrDefault();
    }

    [RelayCommand]
    public Task CreateOrderAsync() => ExecuteGuardedAsync(async ct =>
    {
        ClearMessages();
        decimal biaya = SafeDec(BiayaDouble);
        if (biaya <= 0m)
        {
            ErrorMessage = "Biaya jasa / service harus lebih besar dari Rp 0.";
            return false;
        }

        int qty = Math.Max(1, (int)Math.Round(SafeDec(QtyDouble)));
        decimal disc = SafeDec(DiskonDouble);
        decimal dp = SafeDec(DpDouble);
        int cicilan = (int)Math.Round(SafeDec(CicilanDouble));
        string custNm = string.IsNullOrWhiteSpace(CustomerName) ? "Tunai" : CustomerName.Trim();

        var res = await _api.CreateServiceOrderAsync(new
        {
            kodeService = SelectedService?.KodeService ?? "SVC",
            kodePelanggan = string.IsNullOrWhiteSpace(CustomerCode) ? "Tunai" : CustomerCode.Trim(),
            namaPelanggan = custNm,
            biaya = biaya,
            qty = qty,
            diskonNilai = disc,
            uangMuka = dp,
            jmlCicilan = cicilan,
            tglSelesai = TglSelesai.DateTime,
            keterangan = Keterangan?.Trim() ?? string.Empty,
            status = "Proses"
        }, ct);

        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal membuat order service.";
            return false;
        }

        string? printWarn = null;
        if (ShouldPrint && _hardware is not null && _terminal is not null)
        {
            decimal total = Math.Max(0m, biaya * qty - disc);
            var txt = ReceiptFormatter.FormatServiceReceiptText(
                _storeName,
                "TANDA TERIMA SERVICE",
                res.Data ?? "-",
                custNm,
                SelectedService?.NamaService ?? "Service",
                total,
                dp,
                "Proses",
                Keterangan?.Trim() ?? string.Empty,
                _terminal.ReceiptColumns);
            if (!_hardware.PrintRawEscPos(_terminal.PrinterName, ReceiptFormatter.BuildEscPosBytes(txt), out var printErr))
                printWarn = printErr ?? "Printer tanda terima service gagal mencetak.";
        }

        if (!string.IsNullOrWhiteSpace(printWarn))
            ErrorMessage = $"Order service tersimpan ({res.Data}), namun cetak gagal: {printWarn}";
        else
            InfoMessage = $"Order service berhasil disimpan ({res.Data}).";

        await LoadAllAsync();
        return true;
    });

    [RelayCommand]
    public Task UpdateStatusAsync() => ExecuteGuardedAsync(async ct =>
    {
        ClearMessages();
        if (SelectedOrder is null)
        {
            ErrorMessage = "Pilih salah satu order service terlebih dahulu.";
            return false;
        }

        var ord = SelectedOrder.Row;
        string st = SelectedStatusUpdate ?? "Selesai";
        var res = await _api.UpdateServiceOrderAsync(ord.Notrans, new
        {
            status = st,
            biaya = SafeDec(EditBiayaDouble),
            keterangan = EditKeterangan?.Trim(),
            tglSelesai = st == "Selesai" ? DateTime.Today : (DateTime?)null,
            tglAmbil = st == "Diambil" ? DateTime.Today : (DateTime?)null
        }, ct);

        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal memperbarui status order service.";
            return false;
        }

        InfoMessage = $"Status {ord.Notrans} diperbarui menjadi {st}.";
        await LoadAllAsync();
        return true;
    });

    [RelayCommand]
    public Task PayInstallmentAsync() => ExecuteGuardedAsync(async ct =>
    {
        ClearMessages();
        if (SelectedOrder is null || SelectedInstallment is null)
        {
            ErrorMessage = "Pilih order service dan termin cicilan yang akan dibayar.";
            return false;
        }

        var ord = SelectedOrder.Row;
        var inst = SelectedInstallment.Row;
        decimal pot = SafeDec(InstPotonganDouble);
        decimal denda = SafeDec(InstDendaDouble);
        string ket = string.IsNullOrWhiteSpace(InstKeterangan) ? "Bayar via FrontDesk" : InstKeterangan.Trim();

        var res = await _api.PayServiceInstallmentAsync(ord.Notrans, new
        {
            cicilanKe = inst.CicilanKe,
            potongan = pot,
            denda = denda,
            keterangan = ket
        }, ct);

        if (!res.Success)
        {
            ErrorMessage = res.Error ?? "Gagal membayar termin cicilan service.";
            return false;
        }

        string? printWarn = null;
        if (ShouldPrint && _hardware is not null && _terminal is not null)
        {
            var txt = ReceiptFormatter.FormatInstallmentReceiptText(
                _storeName,
                ord.Pelanggan,
                "Tunai",
                ord.Notrans,
                [(ord.Notrans, inst.CicilanKe, inst.JmlBayar, pot, denda)],
                _terminal.ReceiptColumns);
            if (!_hardware.PrintRawEscPos(_terminal.PrinterName, ReceiptFormatter.BuildEscPosBytes(txt), out var printErr))
                printWarn = printErr ?? "Printer bukti cicilan service gagal mencetak.";
        }

        if (!string.IsNullOrWhiteSpace(printWarn))
            ErrorMessage = $"Termin #{inst.CicilanKe} dilunasi, namun cetak gagal: {printWarn}";
        else
            InfoMessage = $"Termin #{inst.CicilanKe} order {ord.Notrans} berhasil dilunasi!";

        await LoadAllAsync();
        return true;
    });
}
